using System;
using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

// H2.5: Ch1Rictusempra's fire crabs — hgame.firecrab / firecrabSmall (Rictusempra flips them onto their backs, Flipendo
// then pushes them; on a ledge a flipped crab falls and stays flipped), their fire spell hgame.spellFireSmall, the
// Rictusempra spell, and HChar's Flipendo push / landing / carrying. Golden: h2_5 ch1_crab (H25CreatureTests).

namespace HP.Game.HP2.hgame
{
    public partial class HChar
    {
        /// <summary>hgame.HChar.ObjectPickup: hold an ownerless actor on a bone (no collision).</summary>
        public virtual bool ObjectPickup(Actor obj, Name nHoldingBone)
        {
            if (obj.Owner != null) return false;
            aHolding = obj;
            aHolding.SetOwner(this);
            AttachToOwner(aHolding, nHoldingBone);
            aHolding.SetCollision(false, false, false);
            PlaySound(new ObjRef("HPSounds.Magic_sfx.pickup11"));
            return true;
        }

        /// <summary>
        /// a.AttachToOwner(OwnerBone) (Engine.Actor.AttachToOwner: PHYS_Trailer on the owner's bone; H2.8: the trailer
        /// follows the bone each tick, HP.Sim physTrailerKwV79).
        /// </summary>
        public static void AttachToOwner(Actor a, Name OwnerBone) => a.AttachToOwner(OwnerBone);

        /// <summary>hgame.HChar.ObjectThrow: the held actor falls with the throw velocity.</summary>
        public virtual void ObjectThrow(Vector vThrow, bool bCollideActors, bool bCollideWorld)
        {
            if (aHolding == null) return;
            aHolding.SetPhysics(EPhysics.PHYS_Falling);
            aHolding.AnimBone = 0;
            aHolding.SetCollision(bCollideActors, aHolding.bBlockActors, aHolding.bBlockPlayers);
            aHolding.bCollideWorld = bCollideWorld;
            aHolding.Velocity = vThrow;
            aHolding.SetOwner(null);
            aHolding = null;
        }

        /// <summary>hgame.HChar.HandleSpellFlipendo: a flip-pushable character is knocked away from Harry.</summary>
        public override bool Global_HandleSpellFlipendo(baseSpell spell, Vector vHitLocation)
        {
            base.Global_HandleSpellFlipendo(spell, vHitLocation);
            if (bFlipPushable)
            {
                SetPhysics(EPhysics.PHYS_Falling);
                Velocity = Normal(Location - PlayerHarry.Location) * fFlipPushForceXY;
                Velocity.Z = fFlipPushForceZ;
            }
            return true;
        }

        /// <summary>hgame.HChar.Landed: a flip-pushable character walks again, stopped.</summary>
        public override void Global_Landed(Vector HitNormal)
        {
            base.Global_Landed(HitNormal);
            if (bFlipPushable)
            {
                SetPhysics(EPhysics.PHYS_Walking);
                Acceleration = Vector.Zero;
                Velocity = Vector.Zero;
            }
        }
    }

    public partial class HPawn
    {
        public virtual bool Global_HandleSpellFlipendo(baseSpell spell, Vector vHitLocation) => false;
        public virtual bool Global_HandleSpellDiffindo(baseSpell spell, Vector vHitLocation) => false;
        public virtual bool Global_HandleSpellAlohomora(baseSpell spell, Vector vHitLocation) => false;
        public virtual bool Global_HandleSpellSpongify(baseSpell spell, Vector vHitLocation) => false;
        public virtual bool HandleSpellRictusempra(baseSpell spell, Vector vHitLocation) => false;
        public virtual bool HandleSpellSkurge(baseSpell spell, Vector vHitLocation) => false;
        public virtual bool HandleSpellEcto(baseSpell spell, Vector vHitLocation) => false;
        public virtual bool HandleSpellLumos(baseSpell spell, Vector vHitLocation) => false;

        /// <summary>hgame.HPawn.OnSpellHit: a spell-triggered pawn sends its Event.</summary>
        public virtual void OnSpellHit(baseSpell spell, Vector vHitLocation)
        {
            if (bSpellCausesTrigger) TriggerEvent(Event, this, this);
        }

        /// <summary>
        /// hgame.HPawn.SpawnSpell: a spell of the class (or the target's vulnerable spell) cast by this pawn at the target;
        /// at Harry it flies 2× (medium) / 3× (hard) as fast.
        /// </summary>
        public virtual baseSpell SpawnSpell(Type spellClass, Actor aTarget = null)
        {
            if (spellClass == null && aTarget != null && aTarget.eVulnerableToSpell != ESpellType.SPELL_None)
                spellClass = (PlayerHarry.Weapon as baseWand)?.GetClassFromSpellType(aTarget.eVulnerableToSpell);
            var spell = Spawn(spellClass) as baseSpell;
            if (spell == null) return null;   // Accessed None in the original
            spell.InitSpell(this, aTarget);
            if (aTarget is harry || aTarget == PlayerHarry)
            {
                int d = PlayerHarry.Difficulty;
                if (d == 1) { spell.Speed *= 2; spell.Velocity = spell.Rotation.Vector() * spell.Speed; }
                else if (d == 2) { spell.Speed *= 3; spell.Velocity = spell.Rotation.Vector() * spell.Speed; }
            }
            return spell;
        }
    }

    /// <summary>Hand port of hgame.firecrab (the large crab's own states are a later chunk).</summary>
    public partial class firecrab
    {
        static readonly Dictionary<Type, Actor> _defaults = new Dictionary<Type, Actor>();
        /// <summary>The class default object (DrawScale / CollisionRadius / CollisionHeight / flip forces).</summary>
        protected Actor Default
        {
            get
            {
                var t = GetType();
                lock (_defaults) { if (!_defaults.TryGetValue(t, out var d)) _defaults[t] = d = (Actor)Activator.CreateInstance(t); return d; }
            }
        }

        void ScaleCollisionIfLarge()
        {
            var d = Default;
            if (DrawScale != d.DrawScale && this is firecrabLarge)
                SetCollisionSize(d.CollisionRadius * DrawScale / d.DrawScale, d.CollisionHeight * DrawScale / d.DrawScale);
        }

        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            ScaleCollisionIfLarge();
            AmbientSound = WalkingSound;
        }

        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetPhysics(EPhysics.PHYS_Walking);
            LoopAnim(new Name("Idle"));
            vHome = Location;
            TimeUntilNextFire = TimeUntilNextFireDefault;
            iNumSpellHitsToFlip = iNumSpellHitsToFlipDefault;
            fHighestZ = Location.Z;
            fTimeOnBack = fTimeSpentOnBack;
        }

        /// <summary>hgame.firecrab.playHitSound: one of three ouches and the hit sound (random volume and pitch).</summary>
        public virtual void playHitSound()
        {
            string s;
            switch (Rand(3)) { case 0: s = "HPSounds.Critters_sfx.firecrab_ouch_A"; break; case 1: s = "HPSounds.Critters_sfx.firecrab_ouch_B"; break; default: s = "HPSounds.Critters_sfx.firecrab_ouch_C"; break; }
            float v = RandRange(0.6f, 1.0f), p = RandRange(0.8f, 1.2f);
            PlaySound(new ObjRef(s), SoundSlot.None, v, false, 10000f, p);
            v = RandRange(0.6f, 1.0f); p = RandRange(0.8f, 1.2f);
            PlaySound(new ObjRef("HPSounds.Critters_sfx.firecrab_hit"), SoundSlot.None, v, false, 10000f, p);
        }

        public virtual void playFlipSound()
        {
            Rand(2);
            float v = RandRange(0.8f, 1.0f), p = RandRange(0.8f, 1.2f);
            PlaySound(new ObjRef("HPSounds.Critters_sfx.firecrab_ss_fcb_turn_01E"), SoundSlot.None, v, false, 10000f, p);
        }

        protected void PlayLandOnBack()
        {
            float v = RandRange(0.9f, 1.0f), p = RandRange(0.8f, 1.2f);
            PlaySound(new ObjRef("HPSounds.Critters_sfx.SPI_large_LandOnBack"), SoundSlot.None, v, false, 200000f, p);
        }

        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType)
        {
            if (DamageType == "ZonePain") Destroy();
        }

        public override void PlayerCutCapture()
        {
            if (!IsInState("stayFlipped")) GotoState("CutIdle");
        }

        public override void PlayerCutRelease()
        {
            TimeUntilNextFire = TimeUntilNextFireDefault;
            eVulnerableToSpell = ESpellType.SPELL_Rictusempra;
        }

        /// <summary>hgame.firecrab.OnALedge: nothing within 35 uu below the point.</summary>
        public virtual bool OnALedge(Vector Loc) => FastTrace(Loc + new Vector(0f, 0f, -35f), Loc);

        /// <summary>
        /// hgame.firecrab.pushDirection: of 16 directions around the crab, the ones whose rim point is not over a ledge; ≤2
        /// solid → straight down, ≤9 → away from the middle solid one, else none.
        /// </summary>
        public virtual Vector pushDirection()
        {
            var fRotation = new float[16];
            int n = 0;
            var Facing = (PlayerHarry.Location - Location).Rotation();
            for (int c = 1; c <= 16; c++)
            {
                Facing.Yaw = 65536 / 16 * c;
                var p = Location + Facing.Vector() * CollisionRadius;
                if (!OnALedge(p)) fRotation[n++] = 65536f / 16 * c;
            }
            if (n <= 2) return new Vector(0f, 0f, -1f);
            if (n <= 9)
            {
                Facing = (PlayerHarry.Location - Location).Rotation();
                Facing.Yaw = (int)fRotation[n / 2];
                var p = Location + Facing.Vector() * CollisionRadius;
                return Normal(Location - p);
            }
            return Vector.Zero;
        }

        public static Vector GetFacing(Actor A) => A.Rotation.Vector();

        /// <summary>hgame.firecrab.Landed: a fall of more than 25 uu (with the check on) leaves it flipped.</summary>
        public override void Global_Landed(Vector HitNormal)
        {
            base.Global_Landed(HitNormal);
            ScaleCollisionIfLarge();
            float fFall = fHighestZ - Location.Z;
            if (fFall > 25f && bFallDistanceCheck) GotoState("stayFlipped");
        }

        public override void Global_Falling() => base.Global_Falling();

        /// <summary>hgame.firecrab.HitByThrownObject: four times as long on its back, flipped at once.</summary>
        public override void HitByThrownObject(int Damage, HPawn InstigatedBy, Vector HitLocation, Vector Momentum, Name ObjectType)
        {
            fTimeOnBack = fTimeSpentOnBack * 4;
            iNumSpellHitsToFlip = 1;
            HandleSpellRictusempra(null, HitLocation);
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (Other == this) GotoState("stayFlipped");
        }

        public partial class CutIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (firecrab)a;
                self.TimeUntilNextFire = 1.4100654E+09f;
                self.GotoState("patrol");
                return Stop;
            }
        }

        public new partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (firecrab)a;
                self.AmbientSound = default;
                self.LoopAnim(new Name("Idle"));
                return Stop;
            }
        }

        /// <summary>state FallOverLedge: on its back, pushed off the ledge at 3× ground speed until it lands.</summary>
        public partial class FallOverLedge
        {
            public override void BeginState(Actor a)
            {
                var self = (firecrab)a;
                self.fHighestZ = self.Location.Z;
                self.eVulnerableToSpell = ESpellType.SPELL_Flipendo;
                self.LoopAnim(new Name("onback"));
                if (self.bFalling && self.OnALedge(self.Location)) self.vPush = self.pushDirection();
                self.bFalling = true;
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (firecrab)a;
                self.Global_HitWall(HitNormal, Wall);
                self.Acceleration = Vector.Zero;
                self.Velocity = Vector.Zero;
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (firecrab)a;
                self.Global_Tick(DeltaTime);
                self.MoveSmooth(self.vPush * (self.GroundSpeed * 3) * DeltaTime);
            }
        }

        /// <summary>state stayFlipped: on its back for good (Flipendo still pushes it, weaker for the small crab).</summary>
        public partial class stayFlipped
        {
            static readonly string[] _labels = { "Begin", "onBackloop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (firecrab)a;
                switch (pc)
                {
                    case 0:
                        self.eVulnerableToSpell = ESpellType.SPELL_Flipendo;
                        if (self is firecrabSmall)
                        {
                            var d = (firecrab)self.Default;
                            self.fFlipPushForceXY = 0.5f * d.fFlipPushForceXY;
                            self.fFlipPushForceZ = 0.4f * d.fFlipPushForceZ;
                        }
                        self.TimeUntilNextFire = 999999f;
                        self.LoopAnim(new Name("onback"));
                        goto case 1;
                    case 1:
                        self.TimeUntilNextFire = 999999f;
                        self.Sleep(1.0f);
                        return 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.firecrabSmall: patrols, turns its back to Harry and lobs fire; Rictusempra (or a
    /// Flipendo) flips it for fTimeOnBack seconds.</summary>
    public partial class firecrabSmall
    {
        /// <summary>The Flipendo hit: flipped unless already flipped for good over a ledge.</summary>
        public override bool Global_HandleSpellFlipendo(baseSpell spell, Vector vHitLocation)
        {
            base.Global_HandleSpellFlipendo(spell, vHitLocation);
            HitWhileMaybeFlipped();
            return true;
        }

        public override bool HandleSpellRictusempra(baseSpell spell, Vector vHitLocation)
        {
            base.HandleSpellRictusempra(spell, vHitLocation);
            HitWhileMaybeFlipped();
            return true;
        }

        void HitWhileMaybeFlipped()
        {
            if (!IsInState("stayFlipped")) GotoState("stateHitBySpell");
            else if (!CheckStayFlipped())
            {
                var d = Default;
                SetCollisionSize(d.CollisionRadius * DrawScale / d.DrawScale, d.CollisionHeight * DrawScale / d.DrawScale);
                bFalling = false;
                GotoState("stateHitBySpell");
            }
        }

        public virtual bool CheckStayFlipped() => OnALedge(Location);

        /// <summary>hgame.firecrabSmall.Tick: outside attacks, hits and flips the fire timer runs; at 0, Harry within
        /// fAttackRange and seeing it → AttackHarry, else 2 s more.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (IsInState("AttackHarry") || IsInState("throwing") || IsInState("CutIdle") || IsInState("stateHitBySpell")
                || IsInState("DoFlip") || IsInState("strafeAround") || IsInState("FallOverLedge") || IsInState("stayFlipped")) return;
            TimeUntilNextFire -= DeltaTime;
            if (TimeUntilNextFire < 0f)
            {
                if (VSize(PlayerHarry.Location - Location) < fAttackRange && PlayerCanSeeMe())
                {
                    TimeUntilNextFire = TimeUntilNextFireDefault;
                    GotoState("AttackHarry");
                }
                else TimeUntilNextFire = 2.0f;
            }
        }

        public virtual void PlayRoarSound()
        {
            string s;
            switch (Rand(4))
            {
                case 0: s = "HPSounds.Critters_sfx.firecrab_roar"; break;
                case 1: s = "HPSounds.Critters_sfx.firecrab_roar_A"; break;
                case 2: s = "HPSounds.Critters_sfx.firecrab_roar_B"; break;
                default: s = "HPSounds.Critters_sfx.firecrab_roar_C"; break;
            }
            RoarSound = new ObjRef(s);
            float v = RandRange(0.6f, 1.0f), p = RandRange(0.8f, 1.2f);
            PlaySound(RoarSound, SoundSlot.None, v, false, 10000f, p);
        }

        Vector Away() => Location + (Location - PlayerHarry.Location);

        /// <summary>state stateHitBySpell: the last hit needed flips it (DoFlip); else knocked back, a look, patrol.</summary>
        public partial class stateHitBySpell
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void BeginState(Actor a) => ((firecrab)a).AmbientSound = default;

            public override int Code(Actor a, int pc)
            {
                var self = (firecrabSmall)a;
                switch (pc)
                {
                    case 0:
                        if (--self.iNumSpellHitsToFlip <= 0)
                        {
                            if (self.AnimSequence == "flip2back" || self.AnimSequence == "onback")
                            {
                                if (self.fTimeOnBack < 5f) self.fTimeOnBack = 5f;
                            }
                            else { self.Acceleration = Vector.Zero; self.Velocity = Vector.Zero; }
                            self.GotoState("DoFlip");
                            return Stop;
                        }
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.PlayAnim(new Name("KnockBack"));
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.PlayAnim(new Name("Look"));
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.TimeUntilNextFire += 1.0f;
                        self.AmbientSound = self.WalkingSound;
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state DoFlip: flip onto the back (Flipendo-vulnerable), fTimeOnBack seconds, recover, patrol; at rest on a
        /// ledge it falls over it instead.</summary>
        public partial class DoFlip
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void BeginState(Actor a) => ((firecrab)a).playHitSound();

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (firecrabSmall)a;
                self.Global_Tick(DeltaTime);
                if (VSize(self.Velocity) > 5f) return;
                if (self.OnALedge(self.Location))
                {
                    self.vPush = self.pushDirection();
                    // A Flipendo hit can send a crab through DoFlip again while it is still over the ledge.
                    if (!self.bFalling) self.SetCollisionSize(Math.Max(1f, self.CollisionRadius - 10f), self.CollisionHeight);
                    self.GotoState("FallOverLedge");
                }
                else
                {
                    var d = (firecrab)self.Default;
                    self.fFlipPushForceXY = d.fFlipPushForceXY;
                    self.fFlipPushForceZ = d.fFlipPushForceZ;
                }
            }

            public override int Code(Actor a, int pc)
            {
                var self = (firecrabSmall)a;
                switch (pc)
                {
                    case 0:
                        self.fHighestZ = self.Location.Z;
                        self.eVulnerableToSpell = ESpellType.SPELL_Flipendo;
                        self.PlayAnim(new Name("flip2back"));
                        self.Sleep(1.0f);
                        return 1;
                    case 1:
                        if (self.Physics != EPhysics.PHYS_Falling) self.PlayLandOnBack();
                        self.Sleep(1.0f);
                        return 2;
                    case 2:
                        self.LoopAnim(new Name("onback"));
                        self.Sleep(self.fTimeOnBack);
                        return 3;
                    case 3:
                        self.LoopAnim(new Name("recover"));
                        self.Sleep(1.0f);
                        return 4;
                    case 4:
                        self.playFlipSound();
                        self.eVulnerableToSpell = ESpellType.SPELL_Rictusempra;
                        self.Sleep(1.1f);
                        return 5;
                    case 5:
                        if (self.Physics != EPhysics.PHYS_Falling) self.PlayLandOnBack();
                        self.Sleep(0.5f);
                        return 6;
                    case 6:
                        self.LoopAnim(new Name("Look"));
                        self.FinishAnim();
                        return 7;
                    case 7:
                        self.LoopAnim(new Name("Idle"));
                        self.TimeUntilNextFire += 1.0f;
                        self.AmbientSound = self.WalkingSound;
                        self.fTimeOnBack = self.fTimeSpentOnBack;
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state AttackHarry: stop, (roar facing Harry,) turn the back to Harry, throwing.</summary>
        public partial class AttackHarry
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void Tick(Actor a, float DeltaTime) { }

            public override int Code(Actor a, int pc)
            {
                var self = (firecrabSmall)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim(new Name("Idle"));
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.AmbientSound = default;
                        if (!self.bPlayRoar) goto case 10;
                        self.TurnTo(self.PlayerHarry.Location);
                        return 2;
                    case 2:
                        self.PlayRoarSound();
                        self.PlayAnim(new Name("roar"));
                        self.FinishAnim();
                        return 10;
                    case 10:   // Wait
                        self.TurnTo(self.Away());
                        return 11;
                    case 11:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.TurnTo(self.Away());
                        return 12;
                    case 12:
                        self.Sleep(0.05f);
                        return 13;
                    case 13:
                        self.GotoState("throwing");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state throwing: the pre-attack, then shots over its back while Harry is in sight (backing off when he is
        /// not), strafeAround after the volley, else back to patrolling.</summary>
        public partial class throwing
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void BeginState(Actor a) { var self = (firecrabSmall)a; self.iNumShots = self.iNumShotsBetweenPreAttack; }
            public override void Tick(Actor a, float DeltaTime) { }

            public override void Touch(Actor a, Actor Other)
            {
                if (Other.bBlockActors) a.HitWall(Normal(a.Location - Other.Location), Other);
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                a.SetLocation(a.OldLocation);
                a.Velocity = MirrorVectorByNormal(a.Velocity, HitNormal);
            }

            public override int Code(Actor a, int pc)
            {
                var self = (firecrabSmall)a;
                var h = self.PlayerHarry;
                switch (pc)
                {
                    case 0:
                        self.PlaySound(new ObjRef("HPSounds.Critters_sfx.firecrab_preattack"), SoundSlot.None);
                        self.PlayAnim(new Name("preattack"));
                        self.FinishAnim();
                        return 1;
                    case 1:   // while
                        if (!(self.LineOfSightTo(h) && self.iNumShots > 0)) goto case 20;
                        self.iNumShots--;
                        self.TurnTo(self.Away());
                        return 2;
                    case 2:
                        self.Target = h;
                        self.SetRotation(self.Rotation + new Rotator(0, 32768, 0));
                        self.smallSpell = self.SpawnSpell(typeof(spellFireSmall), h) as spellFireSmall;
                        if (self.smallSpell != null)
                        {
                            self.smallSpell.iDamage = (int)self.SpellDamage;
                            self.smallSpell.fIncreaseHitTimeDistance = self.fIncreaseHitTimeDistance;
                            self.smallSpell.fHitTimeIncrement = self.fHitTimeIncrement;
                            self.smallSpell.iAccuracyMin = self.iAccuracyMin;
                            self.smallSpell.iAccuracyMax = self.iAccuracyMax;
                        }
                        self.SetRotation(self.Rotation + new Rotator(0, 32768, 0));
                        self.PlaySound(self.AttackSound, SoundSlot.None);
                        self.PlayAnim(new Name("Attack"));
                        self.FinishAnim();
                        return 3;
                    case 3:
                        if (!self.LineOfSightTo(h) && self.bMoveAround)
                        {
                            self.TurnTo(self.Away());
                            return 4;
                        }
                        goto case 6;
                    case 4:
                        self.vTemp = Normal(h.Location - self.Location);
                        self.vTemp2 = Vector.Cross(self.Location, h.Location);
                        if (self.vTemp2.Z > 0f) { self.LoopAnim(new Name("StrafeLeft")); self.vTemp2 = -Vector.Cross(self.vTemp, new Vector(0f, 0f, 1f)); }
                        else if (self.vTemp2.Z < 0f) { self.LoopAnim(new Name("StrafeRight")); self.vTemp2 = Vector.Cross(self.vTemp, new Vector(0f, 0f, 1f)); }
                        else { self.LoopAnim(new Name("Walk")); self.vTemp2 = Normal(self.Location - h.Location); }
                        self.Acceleration = self.vTemp2;
                        self.Velocity = self.GroundSpeed * self.vTemp2;
                        self.Sleep(1.5f);
                        return 6;
                    case 6:
                        self.Sleep(self.timeBetweenShots);
                        return 1;
                    case 20:
                        if (self.iNumShots <= 0) { self.GotoState("strafeAround"); return Stop; }
                        self.Sleep(0.8f);
                        return 21;
                    case 21:
                        self.TurnTo(self.Location + self.vMoveDir);
                        return 22;
                    case 22:
                        self.vMoveDirRot = self.Rotation;
                        self.vMoveDir = self.vMoveDirRot.Vector();
                        self.TurnTo(self.navP != null ? self.navP.Location : self.Location);   // Accessed None reads a zero vector
                        return 23;
                    case 23:
                        self.AmbientSound = self.WalkingSound;
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state strafeAround: a 0.65 s side step (alternating, 4000 yaw off the side) at strafeSpeed, then throw
        /// again if Harry is in range, else back to patrolling.</summary>
        public partial class strafeAround
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void BeginState(Actor a)
            {
                var self = (firecrabSmall)a;
                self.NormalSpeed = self.GroundSpeed;
                self.GroundSpeed = self.strafeSpeed;
            }

            public override void EndState(Actor a)
            {
                var self = (firecrabSmall)a;
                self.GroundSpeed = self.NormalSpeed;
            }

            public override int Code(Actor a, int pc)
            {
                var self = (firecrabSmall)a;
                var h = self.PlayerHarry;
                switch (pc)
                {
                    case 0:
                        if (!self.bCanStrafe) goto case 10;
                        self.TurnTo(self.Away());
                        return 1;
                    case 1:
                        self.vTemp = Normal(h.Location - self.Location);
                        self.vTemp2 = Vector.Cross(self.Location, h.Location);
                        if (self.StrafeLeft)
                        {
                            self.StrafeLeft = false;
                            self.vTemp2 = -Vector.Cross(self.vTemp, new Vector(0f, 0f, 1f));
                            self.rotationChange = self.vTemp2.Rotation();
                            self.rotationChange.Yaw -= 4000;
                            self.vTemp2 = self.rotationChange.Vector();
                            self.LoopAnim(new Name("StrafeLeft"), 2.0f);
                        }
                        else
                        {
                            self.StrafeLeft = true;
                            self.vTemp2 = Vector.Cross(self.vTemp, new Vector(0f, 0f, 1f));
                            self.rotationChange = self.vTemp2.Rotation();
                            self.rotationChange.Yaw += 4000;
                            self.vTemp2 = self.rotationChange.Vector();
                            self.LoopAnim(new Name("StrafeRight"), 2.0f);
                        }
                        self.Acceleration = self.vTemp2;
                        self.Velocity = self.GroundSpeed * self.vTemp2;
                        self.Sleep(0.65f);
                        return 2;
                    case 2:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.TurnTo(self.Away());
                        return 10;
                    case 10:
                        if (VSize(h.Location - self.Location) < self.fAttackRange)
                        {
                            self.TurnTo(self.Away());
                            return 11;
                        }
                        self.Sleep(0.3f);
                        return 20;
                    case 11:
                        self.GotoState("throwing");
                        return Stop;
                    case 20:
                        self.TurnTo(self.Location + self.vMoveDir);
                        return 21;
                    case 21:
                        self.vMoveDirRot = self.Rotation;
                        self.vMoveDir = self.vMoveDirRot.Vector();
                        self.TurnTo(self.navP != null ? self.navP.Location : self.Location);
                        return 22;
                    case 22:
                        self.AmbientSound = self.WalkingSound;
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.spellRictusempra: flies (drifting off course with distance, three FRand draws), seeks; an
    /// HPawn decides with HandleSpellRictusempra.</summary>
    public partial class spellRictusempra
    {
        public override void OnSpellInit()
        {
            CurrentDir = Rotation.Vector();
            float fDistMod = VSize(TargetActor.Location - Location) / 800f;
            if (fDistMod > 1.0f) fDistMod = 1.0f;
            SeekSpeed += 1.0f - fDistMod;
            CurrentDir.X += (FRand() - 0.4f) * fDistMod;
            CurrentDir.Y += (FRand() - 0.4f) * fDistMod;
            CurrentDir.Z += FRand() * 0.5f * fDistMod;
            SetRotation(CurrentDir.Rotation());
        }

        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation) => ((HPawn)aHit).HandleSpellRictusempra(this, vHitLocation);

        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (spellRictusempra)a;
                self.Velocity = self.Rotation.Vector() * self.Speed;
                self.Acceleration = self.Rotation.Vector() * 10f;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellRictusempra)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.UpdateRotationWithSeeking(fTimeDelta);
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>Hand port of hgame.spellFireSmall (the small crab's fireball, lobbed at a random point around Harry; the
    /// large crab's StateExplosion is a later chunk).</summary>
    public partial class spellFireSmall
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            fxFlyParticleEffect = Spawn(fxFlyParticleEffectClass) as Engine.ParticleFX;
            if (fxFlyParticleEffect != null)
            {
                fxFlyParticleEffect.SetLocation(Location);
            }
            CurrentDir = Normal(Rotation.Vector() + new Vector(0f, 0f, 0.4f));
            SetRotation(CurrentDir.Rotation());
        }

        public override void OnSpellShutdown() { }
        public override bool IsRelevantToMover() => false;

        public virtual float getTime() => VSize(Location - PlayerHarry.Location) / fIncreaseHitTimeDistance * fHitTimeIncrement;

        public override bool Global_OnSpellHitHarry(Actor aHit, Vector HitLocation)
        {
            aHit.TakeDamage(iDamage, Instigator, Vector.Zero, Vector.Zero, Name.None);
            return true;
        }

        public override bool OnSpellHitHPawn(Actor aHit, Vector HitLocation)
        {
            Spawn(typeof(FireballOnHarry), null, default, Location);
            return true;
        }

        public override bool Global_OnSpellHitWall(Actor aWall, Vector HitNormal)
        {
            Spawn(typeof(Fireball), null, default, Location);
            return true;
        }

        /// <summary>hgame.spellFireSmall.GetTarget: a random point within iAccuracyMin..+Max of Harry.</summary>
        public virtual Vector GetTarget()
        {
            var TempRot = new Rotator(0, Rand(65536), 0);
            var TempVector = TempRot.Vector();
            return PlayerHarry.Location + TempVector * (Rand(iAccuracyMax) + iAccuracyMin);
        }

        public virtual void PlayerCutCapture() => GotoState("CutIdle");

        public partial class CutIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (spellFireSmall)a;
                self.OnSpellShutdown();
                self.Destroy();
                return Stop;
            }
        }

        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                if (a.Owner is firecrabLarge) a.GotoState("StateExplosion");
                else a.GotoState("StateFlying");
                return Stop;
            }
        }

        /// <summary>state StateFlying: a ballistic lob onto the target in getTime() seconds.</summary>
        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (spellFireSmall)a;
                self.SetPhysics(EPhysics.PHYS_Falling);
                self.Velocity = self.ComputeTrajectoryByTime(self.Location, self.GetTarget(), self.getTime());
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellFireSmall)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }
}
