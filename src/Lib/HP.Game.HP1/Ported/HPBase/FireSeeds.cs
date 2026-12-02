using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPParticle;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.FireSeedPlant (work/hp1/src/HPBase/FireSeedPlant.uc), the fire-seed plant of Lev2_fire1 (M4.2):
    /// a FSPlantFire burns on it; NormalState puffs FireSeedSmoke at random intervals (Rand(EruptionRange) twice + 2 s);
    /// Flipendo (the first hit sends its Event) makes it erupt (ExplodingState: 'explodestart', two big smokes, three
    /// FireSeeds thrown) — after iNumberHitsToWilt eruptions the fire goes out and it is no longer a target; a bump hurts
    /// a Harry iBumpDamage (any baseHarry already — no co-op change).
    /// </summary>
    public partial class FireSeedPlant
    {
        /// <summary>HPBase.FireSeedPlant.PostBeginPlay: Super; first hit pending; the FSPlantFire trails it (owned by it).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            bFirstHit = true;
            Fire = (FSPlantFire)Spawn(typeof(FSPlantFire), null, default, Location);
            if (Fire != null)
            {
                Fire.SetPhysics(EPhysics.PHYS_Trailer);
                Fire.SetOwner(this);
                // Fire.AttachToOwner(): KW native, the trail follows through PHYS_Trailer.
            }
        }

        /// <summary>
        /// HPBase.FireSeedPlant.TakeSpellEffect: Flipendo (exact class) → the first hit sends Event; next eruption in
        /// Rand(R) + Rand(R) + 2 + R; ExplodingState. No return statement: false.
        /// </summary>
        public override bool Global_TakeSpellEffect(baseSpell spell)
        {
            if (spell != null && spell.GetType() == typeof(spellFlip))
            {
                if (bFirstHit)
                {
                    bFirstHit = false;
                    SendTrigger();
                }
                int R = (int)EruptionRange;
                TimeToNextEruption = Rand(R) + Rand(R) + 2 + EruptionRange;
                GotoState("ExplodingState");
            }
            return false;
        }

        /// <summary>HPBase.FireSeedPlant.Bump: a baseHarry not in 'hit' takes iBumpDamage and is stopped.</summary>
        public override void Global_Bump(Actor other)
        {
            if (other.IsA("baseHarry") && !other.IsInState("hit"))
            {
                other.TakeDamage(iBumpDamage, null, Location, Vector.Zero, Name.None);
                other.Velocity = Vector.Zero;
                other.Acceleration = Vector.Zero;
            }
        }

        /// <summary>HPBase.FireSeedPlant.SendTrigger: trigger every actor tagged Event.</summary>
        public virtual void SendTrigger()
        {
            if (!Event.IsNone)
                foreach (var A in AllActors<Actor>(Event)) A.Trigger(this, this);
        }

        /// <summary>auto state HPBase.FireSeedPlant.NormalState.</summary>
        public partial class NormalState
        {
            /// <summary>HPBase.FireSeedPlant.NormalState.BeginState: next puff in Rand(R) + Rand(R) + 2 s.</summary>
            public override void BeginState(Actor a)
            {
                var self = (FireSeedPlant)a;
                int R = (int)self.EruptionRange;
                self.TimeToNextEruption = self.Rand(R) + self.Rand(R) + 2;
            }

            /// <summary>HPBase.FireSeedPlant.NormalState.AnimEnd: nothing.</summary>
            public override void AnimEnd(Actor self) { }

            /// <summary>HPBase.FireSeedPlant.NormalState.Tick: when the timer runs out, a FireSeedSmoke 80 up and a new timer.</summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (FireSeedPlant)a;
                self.TimeToNextEruption -= deltatime;
                if (self.TimeToNextEruption < 0f)
                {
                    self.Spawn(typeof(FireSeedSmoke), null, default, self.Location + new Vector(0f, 0f, 80f));
                    int R = (int)self.EruptionRange;
                    self.TimeToNextEruption = self.Rand(R) + self.Rand(R) + 2;
                }
            }
        }

        /// <summary>state HPBase.FireSeedPlant.ExplodingState.</summary>
        public partial class ExplodingState
        {
            /// <summary>
            /// HPBase.FireSeedPlant.ExplodingState.BeginState: 'explodestart', the hit smoke, the seeds; one hit fewer to wilt —
            /// some left: NormalState; none: the fire shuts down and it is no longer a projectile target.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (FireSeedPlant)a;
                self.PlayAnim("explodestart");
                self.GenerateHitSmoke();
                self.GenerateSeeds();
                self.iNumberHitsToWilt--;
                if (self.iNumberHitsToWilt > 0)
                {
                    self.GotoState("NormalState");
                }
                else
                {
                    self.Fire?.Shutdown();
                    self.bProjTarget = false;
                }
            }

            /// <summary>HPBase.FireSeedPlant.ExplodingState.GenerateHitSmoke: two FireSeedSmokes 80 up, each with three times the particles.</summary>
            public override void GenerateHitSmoke(FireSeedPlant self)
            {
                for (int i = 0; i < 2; i++)
                {
                    var Smoke = (FireSeedSmoke)self.Spawn(typeof(FireSeedSmoke), null, default, self.Location + new Vector(0f, 0f, 80f));
                    if (Smoke != null) Smoke.ParticlesMax *= 3;
                }
            }

            /// <summary>HPBase.FireSeedPlant.ExplodingState.GenerateSeeds: three FireSeeds at (±20, ±20, 60), each with that as its Direction.</summary>
            public override void GenerateSeeds(FireSeedPlant self)
            {
                var offs = new[] { new Vector(20f, 20f, 60f), new Vector(-20f, -20f, 60f), new Vector(-20f, 20f, 60f) };
                foreach (var o in offs)
                {
                    var Seeds = (FireSeeds)self.Spawn(typeof(FireSeeds), null, default, self.Location + o);
                    if (Seeds != null) Seeds.Direction = o;
                }
            }
        }
    }

    /// <summary>
    /// Hand port of HPBase.FireSeeds (work/hp1/src/HPBase/FireSeeds.uc), the three fire seeds an erupting plant throws:
    /// Created waits for its Direction → Flying (yaw ±2000 random, speed iMin + Rand(iMax − iMin), 30 + Rand(100) up, a
    /// random spin, smoke and fire trails, bounces at half speed) → landedstate once it has stopped (after 1 s): hot,
    /// it burns a Harry within 70 uu (iDamage); cooled below fTemperatureSafeToTouch the trails go out and Harry picks it
    /// up (pickupSeed: it flies into his camera in 0.25 s, +1 seed).
    /// Not the original (co-op, M4.2 §0/§5): the landed seed deals with the nearest player Harry (original: the first
    /// baseHarry); the Harry who picks it up sees it fly into his camera; the seed goes into the shared bag on player 1
    /// (owner decision 2026-11-12, <see cref="baseHarry.SeedBagOwner"/>).
    /// </summary>
    public partial class FireSeeds
    {
        /// <summary>state HPBase.FireSeeds.landedstate.</summary>
        public partial class landedstate
        {
            /// <summary>
            /// HPBase.FireSeeds.landedstate.Tick: cools by dt; cool → trails out, Harry within 70 uu picks it up; hot → Harry
            /// within 70 uu (not in 'hit') is burnt (sound, iDamage) and stopped. Not the original (co-op): the nearest Harry.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (FireSeeds)a;
                self.fTemperature -= deltatime;
                var near = CoopTargets.Nearest(self);
                if (near != null) self.PlayerHarry = near;
                var h = self.PlayerHarry;
                if (self.fTemperature < self.fTemperatureSafeToTouch)
                {
                    if (self.Fire != null) { self.Fire.Shutdown(); self.Fire = null; }
                    if (self.Smoke != null) { self.Smoke.Shutdown(); self.Smoke = null; }
                    if (VSize(LocationOf(h) - self.Location) < 70f) self.GotoState("PickupSeed");
                }
                else
                {
                    if (VSize(LocationOf(h) - self.Location) < 70f && h != null && !h.IsInState("hit"))
                    {
                        self.PlaySound("HPSounds.magic_sfx.pickups.fireseed_hot");
                        h.TakeDamage(self.iDamage, null, self.Location, Vector.Zero, Name.None);
                        h.Velocity = Vector.Zero;
                        h.Acceleration = Vector.Zero;
                    }
                }
            }

            /// <summary>HPBase.FireSeeds.landedstate.BeginState: playerHarry = the first baseHarry.</summary>
            public override void BeginState(Actor a)
            {
                var self = (FireSeeds)a;
                self.PlayerHarry = null;
                foreach (var h in self.AllActors<baseHarry>()) { self.PlayerHarry = h; break; }
            }

            /// <summary>
            /// HPBase.FireSeeds.landedstate.Touch: a baseHarry picks a cool seed up (he becomes its Harry) or is burnt by a
            /// hot one (sound, iDamage, stopped; not while in 'hit').
            /// </summary>
            public override void Touch(Actor a, Actor other)
            {
                var self = (FireSeeds)a;
                if (!other.IsA("BaseHarry")) return;
                if (self.fTemperature < self.fTemperatureSafeToTouch)
                {
                    self.PlayerHarry = (baseHarry)other;
                    self.GotoState("PickupSeed");
                }
                else if (!other.IsInState("hit"))
                {
                    self.PlaySound("HPSounds.magic_sfx.pickups.fireseed_hot");
                    other.TakeDamage(self.iDamage, null, self.Location, Vector.Zero, Name.None);
                    other.Velocity = Vector.Zero;
                    other.Acceleration = Vector.Zero;
                }
            }
        }

        /// <summary>state HPBase.FireSeeds.pickupSeed.</summary>
        public partial class pickupSeed
        {
            /// <summary>
            /// HPBase.FireSeeds.pickupSeed.Tick: fPickupFlyTime −= dt; move by (Harry's camera point (0.75, 0.75, 150) −
            /// location) / (fPickupFlyTime / dt).
            /// </summary>
            public override void Tick(Actor a, float delta)
            {
                var self = (FireSeeds)a;
                self.fPickupFlyTime -= delta;
                Vector target = self.PlayerHarry != null ? self.PlayerHarry.CameraToWorld(new Vector(0.75f, 0.75f, 150f)) : Vector.Zero;
                self.Move((target - self.Location) / (self.fPickupFlyTime / delta));
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HPBase.FireSeeds.pickupSeed code: trails out; no touches, no world collision; the pickup sound; fly 0.25 s
            /// (polled every 0.1 s); +1 seed; destroy. Not the original (co-op): the seed goes into player 1's bag.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (FireSeeds)a;
                switch (pc)
                {
                    case 0:
                        self.Fire?.Shutdown();
                        self.Smoke?.Shutdown();
                        self.Disable("touch");
                        self.bCollideWorld = false;
                        self.PlaySound("HPSounds.magic_sfx.pickups.Fireseed_pickup2");
                        self.fPickupFlyTime = 0.25f;
                        goto case 1;
                    case 1:
                        if (self.fPickupFlyTime > 0f) { self.Sleep(0.1f); return 1; }
                        self.PlayerHarry?.SeedBagOwner().AddSeeds(1);
                        self.Destroy();
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>auto state HPBase.FireSeeds.Created: fly once a Direction is set.</summary>
        public partial class Created
        {
            /// <summary>HPBase.FireSeeds.Created.Tick: a non-zero Direction → Flying.</summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (FireSeeds)a;
                if (VSize(self.Direction) != 0f) self.GotoState("Flying");
            }
        }

        /// <summary>state HPBase.FireSeeds.Flying.</summary>
        public partial class Flying
        {
            /// <summary>
            /// HPBase.FireSeeds.Flying.Tick: spin while it moves more than 0.25 uu a tick or in its first second; then
            /// walking physics and landedstate; the trails follow.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (FireSeeds)a;
                self.TimeSinceSpawned += deltatime;
                if (VSize(self.PreviousLocation - self.Location) > 0.25f || self.TimeSinceSpawned < 1f)
                {
                    self.SetRotation(self.Rotation + self.SeedSpin);
                }
                else
                {
                    self.SetPhysics(EPhysics.PHYS_Walking);
                    self.GotoState("landedstate");
                }
                self.PreviousLocation = self.Location;
                if (self.Smoke != null) self.Smoke.Move(self.Location - self.Smoke.Location);
                if (self.Fire != null) self.Fire.Move(self.Location - self.Fire.Location);
            }

            /// <summary>
            /// HPBase.FireSeeds.Flying.BeginState: direction = Direction's yaw −2000 + Rand(4000); speed iMinInitialVelocity +
            /// Rand(iMax − iMin); 30 + Rand(100) up; spin pitch Rand(0x3ff), yaw Rand(0x3ff); smoke and fire trails; the
            /// fly sound.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (FireSeeds)a;
                Rotator RandRotation = ToRotator(self.Direction);
                RandRotation.Yaw = RandRotation.Yaw - 2000 + self.Rand(4000);
                self.Velocity = Normal(ToVector(RandRotation)) * (self.iMinInitialVelocity + self.Rand(self.iMaxInitialVelocity - self.iMinInitialVelocity));
                self.Velocity.Z = 30 + self.Rand(100);
                self.SeedSpin.Pitch = self.Rand(0x3ff);
                self.SeedSpin.Yaw = self.Rand(0x3ff);
                self.SeedSpin.Roll = 0;
                self.Smoke = (FSSeedSmoke)self.Spawn(typeof(FSSeedSmoke), null, default, self.Location);
                if (self.Smoke != null) { self.Smoke.SetPhysics(EPhysics.PHYS_Trailer); self.Smoke.SetOwner(self); }
                self.Fire = (FSSeedFire)self.Spawn(typeof(FSSeedFire), null, default, self.Location);
                if (self.Fire != null) { self.Fire.SetPhysics(EPhysics.PHYS_Trailer); self.Fire.SetOwner(self); }
                self.TimeSinceSpawned = 0f;
                self.PlaySound("HPSounds.hub2_sfx.fireseed_seeds_fly");
            }

            /// <summary>HPBase.FireSeeds.Flying.HitWall: half speed, mirrored by the wall; the bounce sound.</summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                a.Velocity *= 0.5f;
                a.Velocity = MirrorVectorByNormal(a.Velocity, HitNormal);
                a.PlaySound("HPSounds.hub2_sfx.fireseed_seeds_bounce");
            }

            /// <summary>HPBase.FireSeeds.Flying.Landed: velocity mirrored by the floor (it bounces).</summary>
            public override void Landed(Actor a, Vector HitNormal) => a.Velocity = MirrorVectorByNormal(a.Velocity, HitNormal);

            /// <summary>HPBase.FireSeeds.Flying.Bump: (log only).</summary>
            public override void Bump(Actor self, Actor Other) { }

            /// <summary>HPBase.FireSeeds.Flying.Touch: a flying seed burns a baseHarry (not in 'hit'): iDamage, stopped.</summary>
            public override void Touch(Actor a, Actor other)
            {
                var self = (FireSeeds)a;
                if (other.IsA("BaseHarry") && !other.IsInState("hit"))
                {
                    other.TakeDamage(self.iDamage, null, self.Location, Vector.Zero, Name.None);
                    other.Velocity = Vector.Zero;
                    other.Acceleration = Vector.Zero;
                }
            }
        }
    }

    /// <summary>
    /// Hand port of HPBase.FireSeedTrigger (work/hp1/src/HPBase/FireSeedTrigger.uc): activated (touched by Harry as an
    /// Engine.Trigger), it remembers the first baseHarry's seed count and, in Active, fires its Event once that Harry has
    /// iNumSeedsToCollect more seeds; then it destroys itself. With the shared bag (co-op) the first baseHarry's count is
    /// the bag, so the original rule holds as written.
    /// </summary>
    public partial class FireSeedTrigger
    {
        /// <summary>HPBase.FireSeedTrigger.Activate: Player = the first baseHarry; count now; Active.</summary>
        public override void Activate(Actor Other, Pawn Instigator)
        {
            Player = null;
            foreach (var h in AllActors<baseHarry>()) { Player = h; break; }
            iCurrentNumSeeds = Player != null ? Player.iFireSeedCount : 0;
            GotoState("Active");
        }

        /// <summary>auto state HPBase.FireSeedTrigger.Inactive.</summary>
        public partial class Inactive
        {
            /// <summary>HPBase.FireSeedTrigger.Inactive.BeginState: (log only).</summary>
            public override void BeginState(Actor self) { }
        }

        /// <summary>state HPBase.FireSeedTrigger.Active.</summary>
        public partial class Active
        {
            /// <summary>
            /// HPBase.FireSeedTrigger.Active.Tick: once Player's count reaches iNumSeedsToCollect + the count at
            /// activation, trigger Event (instigator Player) and destroy.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (FireSeedTrigger)a;
                int count = self.Player != null ? self.Player.iFireSeedCount : 0;
                if (count >= (self.iNumSeedsToCollect + self.iCurrentNumSeeds))
                {
                    if (!self.Event.IsNone)
                        foreach (var A in self.AllActors<Actor>(self.Event)) A.Trigger(self.Player, self.Player?.Instigator);
                    self.Destroy();
                }
            }
        }
    }
}
