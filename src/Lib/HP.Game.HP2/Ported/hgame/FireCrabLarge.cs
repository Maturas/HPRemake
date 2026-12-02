using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.9 step 2 (agent hp2potion): the large fire crab (Adv6Goyle, Ch4Spongify, Ch6WizardCard, Adv11a/b): roars, sprays
// small fireballs at Harry when he is close, then lobs a fire grenade (spellFireLarge) that explodes into a burst of
// small fireballs (FireballLarge, spellFireSmall.StateExplosion) and a burning centre (FireballGrenadeCenter).
// Sources: work/hp2/src/hgame/{firecrabLarge,spellFireLarge,FireballLarge,FireballGrenadeCenter,spellFireSmall}.uc.
// Debug ClientMessage lines are left out.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.firecrabLarge.</summary>
    public partial class firecrabLarge
    {
        static readonly string[] _begin = { "Begin" };

        /// <summary>A Flipendo always knocks it over.</summary>
        public override bool Global_HandleSpellFlipendo(baseSpell spell, Vector vHitLocation)
        {
            base.Global_HandleSpellFlipendo(spell, vHitLocation);
            GotoState("stateHitBySpell");
            return true;
        }

        /// <summary>Rictusempra: iNumSpellHitsToFlip hits (3) knock it over (not while it lies flipped).</summary>
        public override bool HandleSpellRictusempra(baseSpell spell, Vector vHitLocation)
        {
            base.HandleSpellRictusempra(spell, vHitLocation);
            if (!IsInState("stayFlipped"))
            {
                if (--iNumSpellHitsToFlip <= 0) GotoState("stateHitBySpell");
            }
            return true;
        }

        /// <summary>hgame.firecrabLarge.Tick: outside attacks and flips, the fire timer runs; at 0 with Harry within
        /// fAttackRange → AttackHarry (no line-of-sight check, unlike the small crab; the timer stays below 0 otherwise).</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (IsInState("AttackHarry") || IsInState("throwing") || IsInState("stateHitBySpell") || IsInState("DoFlip") || IsInState("stayFlipped")) return;
            TimeUntilNextFire -= DeltaTime;
            if (TimeUntilNextFire < 0f && VSize(PlayerHarry.Location - Location) < fAttackRange)
            {
                TimeUntilNextFire = TimeUntilNextFireDefault;
                GotoState("AttackHarry");
            }
        }

        public virtual void PlayRoarSound()
        {
            string s;
            switch (Rand(4))
            {
                case 0: s = "HPSounds.Critters_sfx.firecrab_large_roar"; break;
                case 1: s = "HPSounds.Critters_sfx.firecrab_large_roar_A"; break;
                case 2: s = "HPSounds.Critters_sfx.firecrab_large_roar_B"; break;
                default: s = "HPSounds.Critters_sfx.firecrab_large_roar_C"; break;
            }
            RoarSound = new ObjRef(s);
            float v = RandRange(0.6f, 1.0f), p = RandRange(0.8f, 1.2f);
            PlaySound(RoarSound, SoundSlot.None, v, false, 10000f, p);
        }

        /// <summary>state stateHitBySpell: the walking sound off, DoFlip.</summary>
        public partial class stateHitBySpell
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (firecrabLarge)a;
                self.AmbientSound = default;
                self.fHighestZ = self.Location.Z;
                self.GotoState("DoFlip");
                return Stop;
            }
        }

        /// <summary>state DoFlip: flip onto the back (Flipendo-vulnerable), the landing sound after 1 s, stayFlipped after 2 s.</summary>
        public partial class DoFlip
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (firecrabLarge)a;
                switch (pc)
                {
                    case 0:
                        self.eVulnerableToSpell = ESpellType.SPELL_Flipendo;
                        self.RotationRate.Yaw = 50000;
                        self.playHitSound();
                        self.PlayAnim(new Name("flip2back"));
                        self.Sleep(1.0f);
                        return 1;
                    case 1:
                        if (self.Physics != EPhysics.PHYS_Falling)
                        {
                            float v = self.RandRange(0.9f, 1.0f), p = self.RandRange(0.8f, 1.2f);
                            self.PlaySound(new ObjRef("HPSounds.Critters_sfx.SPI_large_LandOnBack"), SoundSlot.None, v, false, 200000f, p);
                        }
                        self.Sleep(1.0f);
                        return 2;
                    case 2:
                        self.GotoState("stayFlipped");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state AttackHarry: stop, (roar facing Harry), throwing.</summary>
        public partial class AttackHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (firecrabLarge)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim(new Name("Idle"));
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.AmbientSound = default;
                        if (!self.bPlayRoar) goto case 3;
                        self.TurnTo(self.PlayerHarry.Location);
                        return 1;
                    case 1:
                        self.PlayRoarSound();
                        self.PlayAnim(new Name("roar"));
                        self.FinishAnim();
                        return 3;
                    case 3:
                        self.GotoState("throwing");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>
        /// state throwing: back to Harry; within GrenadeOnlyDistance the pre-attack and up to four small fireballs at
        /// Harry's feet (spawned ownerless: their stateIdle lobs them, StateFlying), timeBetweenShots apart; then the
        /// pre-attack and the grenade (spellFireLarge, owned by the crab) over its back; 0.8 s later back to patrolling.
        /// </summary>
        public partial class throwing
        {
            public override void BeginState(Actor a) => ((firecrabLarge)a).spellLocation = Vector.Zero;

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (firecrabLarge)a;
                var h = self.PlayerHarry;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.TurnTo(self.Location + (self.Location - h.Location));
                        return 1;
                    case 1:
                        if (VSize(h.Location - self.Location) < self.GrenadeOnlyDistance)
                        {
                            self.PlaySound(new ObjRef("HPSounds.Critters_sfx.firecrab_preattack"), SoundSlot.None);
                            self.PlayAnim(new Name("preattack"));
                            self.FinishAnim();
                            self.Counter = 0;
                            return 2;
                        }
                        self.Counter = 0;
                        goto case 2;
                    case 2:   // for (Counter = 0; Counter < 4; Counter++)
                        if (self.Counter >= 4) goto case 5;
                        if (VSize(h.Location - self.Location) < self.GrenadeOnlyDistance)
                        {
                            self.DesiredRotation.Yaw = (self.Location - h.Location).Rotation().Yaw;
                            self.spellLocation = h.Location - new Vector(0f, 0f, 5f) + VRand(self) * 10f;
                            self.TempVector = self.spellLocation;
                            self.spellOrigin = self.Location + -self.Rotation.Vector() * 3f;
                            self.spellOrigin += new Vector(0f, 0f, 13f);
                            // Spawn without an owner (HP2's execSpawn default; HP.Sim's helper would make the crab the
                            // owner, and spellFireSmall.stateIdle sends a crab-owned fireball into StateExplosion).
                            self.smallSpell = self.XLevel.SpawnActor(typeof(spellFireSmall), null, default, self.spellOrigin, self.Rotation, self.Instigator) as spellFireSmall;
                            if (self.smallSpell != null)
                            {
                                self.smallSpell.iDamage = (int)self.smallSpellDamage;
                                self.smallSpell.hitTarget = self.spellLocation;
                                self.smallSpell.fIncreaseHitTimeDistance = self.fSmallIncreaseHitTimeDistance;
                                self.smallSpell.fHitTimeIncrement = self.fSmallHitTimeIncrement;
                                self.smallSpell.iAccuracyMin = self.iAccuracyMin;
                                self.smallSpell.iAccuracyMax = self.iAccuracyMax;
                            }
                            self.PlaySound(self.AttackSound, SoundSlot.None);
                            self.PlayAnim(new Name("Attack"));
                            self.FinishAnim();
                            return 3;
                        }
                        goto case 3;
                    case 3:
                        self.Sleep(self.timeBetweenShots);
                        self.Counter++;
                        return 2;
                    case 5:
                        self.PlaySound(new ObjRef("HPSounds.Critters_sfx.firecrab_preattack"), SoundSlot.None);
                        self.PlayAnim(new Name("preattack"));
                        self.FinishAnim();
                        return 6;
                    case 6:
                        self.largeSpell = self.XLevel.SpawnActor(typeof(spellFireLarge), self, default, self.Location + new Vector(0f, 0f, 12f),
                            self.Rotation + new Rotator(0, 32768, 0), self.Instigator) as spellFireLarge;
                        if (self.largeSpell != null)
                        {
                            var g = self.largeSpell;
                            g.fIncreaseHitTimeDistance = self.fLargeIncreaseHitTimeDistance;
                            g.fHitTimeIncrement = self.fLargeHitTimeIncrement;
                            g.iDamage = (int)self.largeSpellDamage;
                            g.GrenadeRadius = self.GrenadeRadius;
                            g.smallDamage = self.smallSpellDamage;
                            g.GrenadeBounceInterval = self.GrenadeBounceInterval;
                            g.GrenadeGravity = self.GrenadeGravity;
                            g.GrenadeExplosionGravity = self.GrenadeExplosionGravity;
                        }
                        self.Sleep(0.8f);
                        return 7;
                    case 7:
                        self.TurnTo(self.Location + self.vMoveDir);
                        return 8;
                    case 8:
                        self.vMoveDirRot = self.Rotation;
                        self.vMoveDir = self.vMoveDirRot.Vector();
                        self.TurnTo(self.navP != null ? self.navP.Location : Vector.Zero);   // Accessed None reads a zero vector
                        return 9;
                    case 9:
                        self.AmbientSound = self.WalkingSound;
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }

            /// <summary>Core.Object.VRand (UObject::execVRand, Core.dll!0x3dda0): appFrand cube samples inside the unit
            /// sphere, normalised (as Bowtruckle's / GNOME's).</summary>
            static Vector VRand(Actor a)
            {
                float x, y, z;
                do
                {
                    x = a.FRand() * 2f - 1f;
                    y = a.FRand() * 2f - 1f;
                    z = a.FRand() * 2f - 1f;
                } while (x * x + y * y + z * z > 1f);
                double inv = 1.0 / System.Math.Sqrt(x * x + y * y + z * z);
                return new Vector((float)(inv * x), (float)(inv * y), (float)(inv * z));
            }
        }
    }

    /// <summary>Hand port of hgame.spellFireLarge: the large crab's grenade, thrown on a ballistic arc at a random point
    /// beside Harry; it explodes (FireballLarge) where it lands, or on a wall once its bounce time is over.</summary>
    public partial class spellFireLarge
    {
        static readonly string[] _begin = { "Begin" };

        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            fxHeadParticleEffect = Spawn(fxHeadParticleEffectClass) as Engine.ParticleFX;
            if (fxHeadParticleEffect != null)
            {
                fxHeadParticleEffect.SetLocation(Location);
                fxHeadParticleEffect.SetRotation(((Actor)System.Activator.CreateInstance(fxHeadParticleEffect.GetType())).Rotation);
            }
            fxFlyParticleEffect = Spawn(fxFlyParticleEffectClass) as Engine.ParticleFX;
            if (fxFlyParticleEffect != null)
            {
                fxFlyParticleEffect.SetLocation(Location);
                fxFlyParticleEffect.SetRotation(((Actor)System.Activator.CreateInstance(fxFlyParticleEffectClass)).Rotation);
            }
        }

        /// <summary>The bounce window (GrenadeBounceInterval) is over: the next wall explodes it.</summary>
        public override void Global_Timer() => bBounce = false;

        public override bool IsRelevantToMover() => false;

        public override void OnSpellShutdown()
        {
            fxHeadParticleEffect?.Shutdown();
            fxFlyParticleEffect?.Shutdown();
        }

        public override bool OnSpellHitHPawn(Actor aHit, Vector HitLocation) => false;

        /// <summary>hgame.spellFireLarge.ShootFireballs (not called by the script): five fireballs around, a view shake.</summary>
        public virtual void ShootFireballs()
        {
            var head = PlayerHarry.Location;
            head.Z += PlayerHarry.CollisionHeight / 2f;
            const int NumFireballs = 5;
            var r = (head - Location).Rotation();
            r.Roll = 0;
            r.Pitch += 65536 * 10 / 4;
            PlayerHarry.ShakeView(0.3f, 200f, 200f);
            for (int I = 0; I < NumFireballs; ++I)
            {
                r.Yaw = 65536 / NumFireballs * I + Rand(10000);
                XLevel.SpawnActor(typeof(spellFireSmall), Owner, default, Location, r, Instigator);
            }
        }

        /// <summary>hgame.spellFireLarge.bounce: back to the last spot, 40 % speed mirrored on the wall, turned off it.</summary>
        public virtual void bounce(Vector HitNormal)
        {
            SetLocation(OldLocation);
            Velocity *= 0.4f;
            Velocity = MirrorVectorByNormal(Velocity, HitNormal);
            fxFlyParticleEffect?.SetRotation(Velocity.Rotation());
            CurrentDir = Rotation.Vector();
            CurrentDir += HitNormal;
            SetRotation(CurrentDir.Rotation());
        }

        public virtual void SetTargetZone(int Z) => eTargetZone = Z == 1 ? enumTargetZone.ZONE_TWO : enumTargetZone.ZONE_ONE;

        /// <summary>hgame.spellFireLarge.SetAngle (not called by the script): the launch pitch for a point behind Harry.</summary>
        public virtual float SetAngle()
        {
            var BehindHarry = (Location - PlayerHarry.Location).Rotation();
            var Target = PlayerHarry.Location + BehindHarry.Vector() * (2f * PlayerHarry.CollisionRadius);
            float Distance = VSize(Location - Target);
            GlobalSpeed = 300f;
            float Gravity = Distance > 550f ? 300f : Distance > 475f ? 200f : 0f;
            float Speed = GlobalSpeed;
            return (float)System.Math.Sin(Distance * Gravity / (Speed * Speed)) / 2f;
        }

        /// <summary>hgame.spellFireLarge.getTime: the flight time grows by fHitTimeIncrement per fIncreaseHitTimeDistance.</summary>
        public virtual float getTime() => VSize(Location - PlayerHarry.Location) / fIncreaseHitTimeDistance * fHitTimeIncrement;

        /// <summary>
        /// hgame.spellFireLarge.GetTarget: 100–199 uu from Harry in a random direction (Rand draws: the yaw offset 0..12287,
        /// its sign, the distance), as written (the offset is added to the owner's yaw from Harry twice).
        /// </summary>
        public virtual Vector GetTarget()
        {
            var directionFromHarry = Normal(Owner.Location - PlayerHarry.Location);
            var rotationFromHarry = directionFromHarry.Rotation();
            int minYaw = rotationFromHarry.Yaw - 4095;
            int randomYaw = minYaw + Rand(12288);
            if (Rand(2) == 0) randomYaw = -randomYaw;
            var TempRot = new Rotator(0, rotationFromHarry.Yaw + randomYaw, 0);
            return PlayerHarry.Location + TempRot.Vector() * (Rand(100) + 100);
        }

        public virtual void PlayerCutCapture() => GotoState("CutIdle");

        public partial class CutIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (spellFireLarge)a;
                self.SetTimer(0f, false);
                self.OnSpellShutdown();
                self.Destroy();
                return Stop;
            }
        }

        public partial class stateIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                a.GotoState("StateFlying");
                return Stop;
            }
        }

        /// <summary>state StateFlying: velocity onto the target in getTime() seconds under GrenadeGravity (applied by Tick).</summary>
        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (spellFireLarge)a;
                self.fGravityEffect = self.GrenadeGravity;
                self.hitTarget = self.GetTarget();
                self.timeToTarget = self.getTime();
                var v = (self.hitTarget - self.Location) / self.timeToTarget;
                v.Z = (self.hitTarget.Z - self.Location.Z - 0.5f * self.fGravityEffect * (self.timeToTarget * self.timeToTarget)) / self.timeToTarget;
                self.Velocity = v;
                self.SetTimer(self.GrenadeBounceInterval, false);
            }

            public override void Landed(Actor a, Vector HitNormal) => a.GotoState("stateExplode");

            public override bool OnSpellHitHarry(baseSpell self, Actor aHit, Vector HitLocation)
            {
                aHit.TakeDamage(((spellFireLarge)self).iDamage, self.Instigator, Vector.Zero, Vector.Zero, Name.None);
                return true;
            }

            public override bool OnSpellHitWall(baseSpell self, Actor aWall, Vector HitNormal)
            {
                var s = (spellFireLarge)self;
                if (!s.bBounce) s.GotoState("stateExplode");
                else s.bounce(HitNormal);
                return false;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellFireLarge)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.Velocity.Z += self.fGravityEffect * fTimeDelta;   // both branches of the original add the gravity
                self.fxFlyParticleEffect?.SetLocation(self.Location);
                self.fxHeadParticleEffect?.SetLocation(self.Location);
            }
        }

        /// <summary>state stateExplode: the burst (FireballLarge, owned by the crab) where the grenade is.</summary>
        public partial class stateExplode
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (spellFireLarge)a;
                self.Fireball = self.XLevel.SpawnActor(typeof(FireballLarge), self.Owner, default, self.Location, self.Rotation, self.Instigator) as FireballLarge;
                if (self.Fireball != null)
                {
                    self.Fireball.GrenadeRadius = self.GrenadeRadius;
                    self.Fireball.iDamage = self.iDamage;
                    self.Fireball.smallDamage = self.smallDamage;
                    self.Fireball.GrenadeExplosionGravity = self.GrenadeExplosionGravity;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.FireballLarge: burns for fLifetime (2.5 s; a touch hurts Harry once, then 0.2 s), then
    /// bursts: damage to Harry by distance inside GrenadeRadius, ten small fireballs outwards, the burning centre.</summary>
    public partial class FireballLarge
    {
        public override void Global_PostBeginPlay()
        {
            SetTimer(fLifetime, false);
            fxGrenadeParticleEffect = Spawn<HPParticle.Crabfire3>();
        }

        public virtual void ShootFireballs()
        {
            var head = PlayerHarry.Location;
            head.Z += PlayerHarry.CollisionHeight / 2f;
            const int NumFireballs = 10;
            var r = (head - Location).Rotation();
            r.Roll = 0;
            r.Pitch += 65536 * 10 / 4;
            // Not the original (co-op, O2 round 3b): every party Harry in the blast (PlayerHarry first; alone: him only).
            foreach (var h in CoopPartyHarrys())
            {
                if (!(VSize(h.Location - Location) < GrenadeRadius)) continue;
                h.ShakeView(0.3f, 200f, 200f);
                float ratio = VSize(h.Location - Location) / GrenadeRadius;
                float grenadeDamage = iDamage - iDamage * ratio;
                h.TakeDamage((int)grenadeDamage, null, Vector.Zero, Vector.Zero, Name.None);
            }
            for (int I = 0; I < NumFireballs; ++I)
            {
                r.Yaw = 65536 / NumFireballs * I + Rand(10000);
                var small = XLevel.SpawnActor(typeof(spellFireSmall), Owner, default, Location + new Vector(0f, 0f, 5f), r, Instigator) as spellFireSmall;
                if (small != null)
                {
                    small.iDamage = (int)smallDamage;
                    small.GrenadeExplosionGravity = GrenadeExplosionGravity;
                }
            }
            var currentLoc = OldLocation;
            var currentRot = Rotation;
            fxGrenadeParticleEffect?.Shutdown();
            Destroy();
            // (an empty loop of the original)
            var centre = XLevel.SpawnActor(typeof(FireballGrenadeCenter), Owner, default, currentLoc, currentRot, Instigator) as FireballGrenadeCenter;
            if (centre != null) centre.iDamage = iDamage;
        }

        public override void Global_Timer() => ShootFireballs();

        public override void Global_Touch(Actor Other)
        {
            if (Other is Pawn p && p == Instigator) return;
            if (Other == PlayerHarry && bTouch)
            {
                Other.TakeDamage((int)iDamage, null, Vector.Zero, Vector.Zero, Name.None);
                SetTimer(0.2f, false);
                bTouch = false;
            }
            PlaySound(new ObjRef("HPSounds.Magic_sfx.spell_hit"), SoundSlot.Interact, 1.0f, false, 2000f, 1.0f);
        }

        public override void Global_Bump(Actor Other) => Global_Touch(Other);
    }

    /// <summary>Hand port of hgame.FireballGrenadeCenter: the burning centre of a burst, fLifetime (2.5 s); a touch hurts
    /// Harry once (then it goes out 0.2 s later).</summary>
    public partial class FireballGrenadeCenter
    {
        public override void Global_PostBeginPlay()
        {
            SetTimer(fLifetime, false);
            fxGrenadeParticleEffect = Spawn<HPParticle.Crabfireball>();
        }

        public override void Global_Timer()
        {
            fxGrenadeParticleEffect?.Shutdown();
            Destroy();
        }

        public override void Global_Touch(Actor Other)
        {
            if (Other is Pawn p && p == Instigator) return;
            if (Other == PlayerHarry && bTouch)
            {
                Other.TakeDamage((int)iDamage, null, Vector.Zero, Vector.Zero, Name.None);
                SetTimer(0.2f, false);
                bTouch = false;
            }
            PlaySound(new ObjRef("HPSounds.Magic_sfx.spell_hit"), SoundSlot.Interact, 1.0f, false, 2000f, 1.0f);
        }

        public override void Global_Bump(Actor Other) => Global_Touch(Other);
    }

    public partial class spellFireSmall
    {
        /// <summary>hgame.spellFireSmall.SetAngle: the launch pitch for a point behind Harry by distance bands (sets
        /// GlobalSpeed 300, or 350 beyond 390 uu).</summary>
        public virtual float SetAngle()
        {
            var BehindHarry = (Location - PlayerHarry.Location).Rotation();
            var Target = PlayerHarry.Location + BehindHarry.Vector() * (2f * PlayerHarry.CollisionRadius);
            float Distance = VSize(Location - Target);
            GlobalSpeed = 300f;
            float Gravity;
            if (Distance > 390f) { Gravity = 350f; GlobalSpeed = 350f; }
            else if (Distance > 356f) Gravity = 300f;
            else Gravity = 200f;
            float s = GlobalSpeed;
            return (float)System.Math.Sin(Distance * Gravity / (s * s)) / 2f;
        }

        /// <summary>state StateExplosion (a burst fireball of the large crab's grenade): out along its yaw at GlobalSpeed,
        /// pitched by SetAngle, under GrenadeExplosionGravity.</summary>
        public partial class StateExplosion
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override void BeginState(Actor a)
            {
                var self = (spellFireSmall)a;
                self.CurrentDir = self.Rotation.Vector();
                self.fGravityEffect = self.GrenadeExplosionGravity;
                self.CurrentDir.Z = self.SetAngle();
                self.Speed = self.GlobalSpeed;
                self.SetRotation(self.CurrentDir.Rotation());
                self.Velocity = self.Rotation.Vector() * self.Speed;
                self.currentVelocity = self.Velocity;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellFireSmall)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.Velocity.Z += self.fGravityEffect * fTimeDelta;
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }

            public override int Code(Actor a, int pc)
            {
                a.Sleep(1.0f);
                return 1;
            }
        }
    }
}
