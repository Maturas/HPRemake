using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HarryPotter;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HProps
{
    /// <summary>
    /// Hand port of HProps.bronzechest (work/hp1/src/HProps/bronzechest.uc), the base of WoodChest and IronChest (M4.1):
    /// waits with 'start' looping; Alohomora (exact class) opens it: chest sound (Rand(4)), 'open', then it spills its
    /// EjectedObjects (beans get the start velocity, frogs and cards twice it), each with a Spawn_flash_1, the landing
    /// sound, and loops 'end'. bRandomBeans re-rolls the contents first (a chocolate frog in the first slot is likelier
    /// the less health Harry has).
    /// </summary>
    public partial class bronzechest
    {
        /// <summary>
        /// HProps.bronzechest.SetupRandomBeans: per slot Rand(100) is drawn first (always), the frog only for slot 0 when
        /// it is below 30 − 30·health of the first baseHarry; else Rand(5) picks one of the five beans.
        /// </summary>
        public virtual void SetupRandomBeans()
        {
            baseHarry p = null;
            foreach (var h in AllActors<baseHarry>()) { p = h; break; }
            for (int iBean = 0; iBean < iNumberOfBeans; iBean++)
            {
                float health = p != null ? p.GetHealth() : 0f; // accessed none reads 0
                if (Rand(100) < (30f - (health * 30f)) && iBean == 0)
                {
                    EjectedObjects[iBean] = typeof(ChocolateFrog);
                }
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

        /// <summary>auto state HProps.bronzechest.waitforspell.</summary>
        public partial class waitforspell
        {
            /// <summary>
            /// HProps.bronzechest.waitforspell.TakeSpellEffect: Alohomora (exact class) → turnover. No return statement:
            /// false (no hit effects).
            /// </summary>
            public override bool TakeSpellEffect(baseProps self, baseSpell Spell)
            {
                if (Spell != null && Spell.GetType() == typeof(spellAloho)) self.GotoState("turnover");
                return false;
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HProps.bronzechest.waitforspell code: loop 'start'; sleep 1 s forever.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.LoopAnim("start"); goto case 1;
                    case 1: a.Sleep(1f); return 1;
                }
                return Stop;
            }
        }

        /// <summary>state HProps.bronzechest.turnover.</summary>
        public partial class turnover
        {
            /// <summary>
            /// HProps.bronzechest.turnover.generateobject: per slot the start velocity (X + Rand(96) − 16) and start point
            /// turned by the chest's rotation; a Spawn_flash_1 there, then the object (beans: velocity, frogs/cards: twice).
            /// </summary>
            public override void generateobject(bronzechest self)
            {
                if (self.bRandomBeans) self.SetupRandomBeans();
                for (int iBean = 0; iBean < self.iNumberOfBeans; iBean++)
                {
                    Vector vel = self.ObjectStartVelocity[iBean];
                    vel.X += (-16 + self.Rand(96));
                    Rotator SpawnDirection = self.Rotation;
                    vel = Rot(vel, SpawnDirection);
                    Vector dir = self.ObjectStartPoint[iBean];
                    dir = Rot(dir, SpawnDirection);
                    dir = dir + self.Location;
                    self.Spawn(typeof(HP.Game.HP1.HPParticle.Spawn_flash_1), null, default, dir, new Rotator(0, 0, 0));
                    Actor newSpawn = self.Spawn(self.EjectedObjects[iBean], null, default, dir);
                    // Accessed None (failed spawn) reads false in both tests.
                    if (newSpawn != null && newSpawn.IsA("jellybean")) newSpawn.Velocity = vel;
                    else if (newSpawn != null && (newSpawn.IsA("chocolatefrog") || newSpawn.IsA("wizzardcardicon"))) newSpawn.Velocity = vel * 2f;
                }
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HProps.bronzechest.turnover code: no longer a spell target; open sound (Rand(4)); 'open' to its end; spill;
            /// the landing sound; loop 'end' (sleep 0.5 s forever).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (bronzechest)a;
                switch (pc)
                {
                    case 0:
                        self.bProjTarget = false;
                        switch (self.Rand(4))
                        {
                            case 0: self.PlaySound("HPSounds.Hub1_sfx.METAL_CHEST_OPEN_2"); break;
                            case 1: self.PlaySound("HPSounds.Hub1_sfx.METAL_CHEST_OPEN_4"); break;
                            case 2: self.PlaySound("HPSounds.Hub1_sfx.WOOD_CHEST_OPEN_1"); break;
                            case 3: self.PlaySound("HPSounds.Hub1_sfx.WOOD_CHEST_OPEN_2"); break;
                        }
                        self.PlayAnim("open");
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.generateobject();
                        self.PlaySound("HPSounds.Hub1_sfx.chest_landing");
                        goto case 1;
                    case 1: // loop:
                        self.LoopAnim("end");
                        self.Sleep(0.5f);
                        return 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of HProps.PadLock (work/hp1/src/HProps/PadLock.uc): a lock on a door, triggered by the door's spell
    /// trigger (Alohomora): a hidden lock only appears on its first trigger; a visible one spawns its flash and is
    /// destroyed timetoUnlock seconds later.
    /// </summary>
    public partial class PadLock
    {
        /// <summary>HProps.PadLock.Trigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bHidden)
            {
                bHidden = false;
                return;
            }
            Spawn(flash);
            SetTimer(timetoUnlock, false);
        }

        /// <summary>HProps.PadLock.Timer: gone.</summary>
        public override void Global_Timer() => Destroy();
    }

    /// <summary>
    /// Hand port of HProps.Star (work/hp1/src/HProps/Star.uc), the challenge star: when Harry touches it, it plays the
    /// pickup sound and flies into his camera (ZoomDist 160 → 0 at 400 uu/s, kept 90° to the view), then adds a star.
    /// </summary>
    public partial class Star
    {
        /// <summary>
        /// The collecting Harry. Not the original (co-op, M4.1 §2 "pickups by any Harry"): any player Harry picks a star
        /// up and it flies into that Harry's camera and counts for him; the original reacts to baseProps.PlayerHarry only
        /// (identical with one player).
        /// </summary>
        public baseHarry Collector;

        baseHarry H => Collector ?? PlayerHarry;

        /// <summary>HProps.Star.Touch: Harry → pickupstar (once).</summary>
        public override void Global_Touch(Actor Other)
        {
            if ((Other == PlayerHarry || (Other is baseHarry h && h.bIsPlayer && h.PlayerIndex >= 0)) && GetStateName() != "pickupstar")
            {
                Collector = (baseHarry)Other;
                GotoState("pickupstar");
            }
        }

        /// <summary>HProps.Star.faceCamera: yaw = camera yaw + 90°, roll = camera pitch, no pitch.</summary>
        public virtual void faceCamera()
        {
            var cam = H?.Cam;
            Rotator r = cam != null ? cam.Rotation : default;
            r.Yaw += 65536 / 4;
            r.Roll = r.Pitch;
            r.Pitch = 0;
            DesiredRotation = r;
            SetRotation(r);
        }

        /// <summary>HProps.Star.ZoomToCamera: ZoomDist ahead of the camera along its view.</summary>
        public virtual void ZoomToCamera()
        {
            var cam = H?.Cam;
            var v = new Vector(ZoomDist, 0f, 0f);
            SetLocation(LocationOf(cam) + Rot(v, cam != null ? cam.Rotation : default));
        }

        /// <summary>state HProps.Star.pickupstar.</summary>
        public partial class pickupstar
        {
            /// <summary>HProps.Star.pickupstar.Tick: ZoomDist −= 400·dt, follow the camera.</summary>
            public override void Tick(Actor a, float delta)
            {
                var self = (Star)a;
                self.ZoomDist -= delta * 400f;
                self.ZoomToCamera();
                self.faceCamera();
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HProps.Star.pickupstar code: no more touches, pickup sound, face the camera, no world collision, ZoomDist
            /// 160; poll every 0.2 s until it reaches 0; +1 star; destroy.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Star)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("Touch");
                        self.PlaySound("HPSounds.magic_sfx.pickup_star");
                        self.faceCamera();
                        self.bCollideWorld = false;
                        self.ZoomDist = 160f;
                        goto case 10;
                    case 10:
                        if (self.ZoomDist > 0f) { self.Sleep(0.2f); return 10; }
                        self.H?.AddStars(1);
                        self.Destroy();
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of HProps.WingardiumBlock (work/hp1/src/HProps/WingardiumBlock.uc), the levitation puzzle block (the
    /// levitation itself is baseProps'): in its auto state 'wing' it returns to its start (with a flash) when it has
    /// fallen more than 100 below it, and snaps onto a block trigger it touches (a Trigger whose ClassProximityType is its
    /// class) and falls there; landing thumps (Rand(3)).
    /// </summary>
    public partial class WingardiumBlock
    {
        bool _inBaseChange;

        /// <summary>auto state HProps.WingardiumBlock.wing.</summary>
        public partial class wing
        {
            /// <summary>
            /// HProps.WingardiumBlock.wing.Landed: thump (Rand(3)); a carried block that does not fit is pushed out of
            /// the instigator and destroyed with damage (Decoration carrying is not used in HP1); no longer carried/bobbing.
            /// </summary>
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (WingardiumBlock)a;
                switch (self.Rand(3))
                {
                    case 0: self.PlaySound("HpSounds.Hub1_sfx.Block_stop1"); break;
                    case 1: self.PlaySound("HpSounds.Hub1_sfx.Block_stop2"); break;
                    case 2: self.PlaySound("HpSounds.Hub1_sfx.Block_stop3"); break;
                }
                if (self.bWasCarried && !self.SetLocation(self.Location))
                {
                    if (self.Instigator != null && VSize(self.Instigator.Location - self.Location) < self.CollisionRadius + self.Instigator.CollisionRadius)
                        self.SetLocation(self.Instigator.Location);
                    self.TakeDamage(1000, self.Instigator, self.Location, new Vector(0f, 0f, 1f) * 900f, "exploded");
                }
                self.bWasCarried = false;
                self.bBobbing = false;
            }

            /// <summary>
            /// HProps.WingardiumBlock.wing.BaseChange (singular): with no base a pushable resting block falls; on a pawn
            /// it is nudged 70 along X or Y (FRand) and falls; on a decoration while falling fast (&lt; −500) it bounces;
            /// otherwise the instigator is cleared. (The damage lines are commented out in the original.)
            /// </summary>
            public override void BaseChange(Actor a)
            {
                var self = (WingardiumBlock)a;
                if (self._inBaseChange) return; // singular
                self._inBaseChange = true;
                try
                {
                    float decorMass = UMath.FMax(1f, self.Mass);
                    self.bBobbing = false;
                    if (self.Base == null && (self.bPushable || self.IsA("Carcass")) && self.Physics == EPhysics.PHYS_None)
                        self.SetPhysics(EPhysics.PHYS_Falling);
                    else if (self.Base is Pawn)
                    {
                        var v = self.Velocity;
                        v.Z = 0f;
                        if (self.FRand() < 0.5f) v.X += 70f;
                        else v.Y += 70f;
                        self.Velocity = v;
                        self.SetLocation(self.Location + self.Velocity);
                        self.SetPhysics(EPhysics.PHYS_Falling);
                    }
                    else if (self.Base is Decoration d && self.Velocity.Z < -500f)
                    {
                        float decorMass2 = UMath.FMax(d.Mass, 1f);
                        var v = self.Velocity;
                        v.Z = 100f;
                        if (self.FRand() < 0.5f) v.X += 70f;
                        else v.Y += 70f;
                        self.Velocity = v;
                        self.SetPhysics(EPhysics.PHYS_Falling);
                    }
                    else self.Instigator = null;
                }
                finally { self._inBaseChange = false; }
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HProps.WingardiumBlock.wing code: fallen &gt; 100 below the start → back to it with a Spawn_flash_2; sleep
            /// 0.5 s; touching a block trigger of its class → not levitating, and (while still a spell target) placed on the
            /// trigger, falling, no longer a spell target; repeat.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (WingardiumBlock)a;
                switch (pc)
                {
                    case 0:
                        if ((self.Location.Z - self.orgloc.Z) < -100f)
                        {
                            self.SetLocation(self.orgloc);
                            self.Spawn(typeof(HP.Game.HP1.HPParticle.Spawn_flash_2), null, default, null, new Rotator(0, 0, 0));
                        }
                        self.Sleep(0.5f);
                        return 100;
                    case 100:
                        if (self.touchingAct != null && !self.touchingAct.bDeleteMe && self.touchingAct is Trigger t)
                        {
                            if (self.GetType() == t.ClassProximityType)
                            {
                                self.bIsLevitating = false;
                                if (self.bProjTarget)
                                {
                                    self.SetLocation(t.Location);
                                    self.SetPhysics(EPhysics.PHYS_Falling);
                                    self.bProjTarget = false;
                                }
                            }
                        }
                        goto case 0;
                }
                return Stop;
            }
        }
    }
}
