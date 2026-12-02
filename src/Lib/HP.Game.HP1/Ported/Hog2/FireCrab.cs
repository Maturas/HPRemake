using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hog2
{
    /// <summary>
    /// Hand port of Hog2.FireCrab (work/hp1/src/Hog2/FireCrab.uc), the fire crab of Lev2_fire1 (M4.2): it carries a wand
    /// set to spellFire; idle in baseChar's patrol (or wandering in PatrolForHarry), it attacks when Harry is within
    /// fAttackRange and a player can see it (attackHarry → throwing: 1, or 3–4 with Rand(4) == 0, fire blasts thrown
    /// backwards over its shell at a 12° pitch, Rand(3) blast sounds). Only Flipendo affects it: a hit sound (Rand(2)),
    /// iNumSpellHitsToFlip hits (medium: 2) flip it on its back (DoFlip, fTimeSpentOnBack, sliding when hit again) — else
    /// a short hit reaction (stateHitBySpell). Rand(12) idle sounds while wandering.
    /// Not the original (co-op, M4.2 §0): the crab deals with one Harry (<see cref="DealingWith"/>): the nearest player
    /// Harry when it decides to attack, the caster of the Flipendo that hits it; with one player always playerHarry.
    /// </summary>
    public partial class FireCrab
    {
        /// <summary>Not the original (co-op): the Harry this crab deals with; None reads as player 1's Harry.</summary>
        public baseHarry CoopTarget;

        /// <summary>The Harry this crab deals with (co-op target, else player 1's Harry = the original's playerHarry).</summary>
        public baseHarry DealingWith => CoopTarget != null && !CoopTarget.bDeleteMe ? CoopTarget : PlayerHarry;

        /// <summary>
        /// HPBase.FireCrab.PostBeginPlay: Super; a baseWand (its weapon) with spellFire; walking, colliding; a random
        /// heading (FRand turn); tether here; first fire check in FRand() s; ground speed and hits-to-flip by size.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            var weap = Spawn<baseWand>();
            if (weap != null)
            {
                weap.BecomeItem();
                weap.SetOwner(this);          // AddInventory
                if (Weapon == null)           // WeaponSet
                {
                    Weapon = weap;
                    weap.RaiseUp(null);
                }
                weap.GiveAmmo(this);
                weap.SelectSpell(typeof(spellFire));
            }
            SetPhysics(EPhysics.PHYS_Walking);
            SetCollision(true, true, true);
            vMoveDir = new Vector(1f, 0f, 0f);
            vMoveDirRot.Yaw = (int)(65536.0f * FRand());
            vMoveDirRot.Pitch = 0;
            vMoveDirRot.Roll = 0;
            vMoveDir = Rot(vMoveDir, vMoveDirRot);
            SetRotation(vMoveDirRot);
            vOriginalLoc = Location;
            bOutsideOfTether = false;
            TimeUntilNextFire = FRand() * 1.0f;
            fRotVel = 0f;
            GroundSpeed = CrabGroundSpeed[(int)eCrabSize];
            switch (eCrabSize)
            {
                case enumCrabSize.CRAB_SMALL: iNumSpellHitsToFlipStart = 1; break;
                case enumCrabSize.CRAB_MEDIUM: iNumSpellHitsToFlipStart = 2; break;
                case enumCrabSize.CRAB_LARGE: iNumSpellHitsToFlipStart = 3; break;
            }
            iNumSpellHitsToFlip = iNumSpellHitsToFlipStart;
        }

        /// <summary>Hog2.FireCrab.TakeDamage: ZonePain (lava) destroys it; anything else is ignored.</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType)
        {
            if (DamageType == "ZonePain") Destroy();
        }

        /// <summary>
        /// Hog2.FireCrab.TakeSpellEffect: not Flipendo → true (hit effects only); Flipendo: hit sound (Rand(2)); on its
        /// back → slide away from Harry (+400 speed) and flip again; else after the last hit to flip → DoFlip, otherwise
        /// stateHitBySpell; stays a Flipendo target. No return after that: false.
        /// Not the original (co-op): "Harry" is the Flipendo's caster when he is a player Harry.
        /// </summary>
        public override bool Global_TakeSpellEffect(baseSpell spell)
        {
            if (spell == null || spell.GetType() != typeof(spellFlip)) return true;
            if (CoopTargets.IsPlayerHarry(this, spell.Instigator)) CoopTarget = (baseHarry)spell.Instigator;
            switch (Rand(2))
            {
                case 0: PlaySound("HPSounds.firecrab_sfx.Fire_Crab_Hit_01", SoundSlot.None); break;
                case 1: PlaySound("HPSounds.firecrab_sfx.Fire_Crab_Hit_02", SoundSlot.None); break;
            }
            if (IsInState("DoFlip"))
            {
                Vector v = Location - LocationOf(DealingWith);
                v.Z = 0f;
                v = Normal(v);
                vnExtraSlideVelocity += v;
                vnExtraSlideVelocity = Normal(vnExtraSlideVelocity);
                fExtraSlideSpeed += 400f;
                GotoState("DoFlip");
            }
            else
            {
                if (--iNumSpellHitsToFlip <= 0)
                {
                    iNumSpellHitsToFlip = iNumSpellHitsToFlipStart;
                    GotoState("DoFlip");
                }
                else GotoState("stateHitBySpell");
            }
            bFlipTarget = true;
            return false;
        }

        /// <summary>Hog2.FireCrab.AdjustAim: its own rotation pitched up 12° (the blasts are lobbed).</summary>
        public virtual Rotator AdjustAim(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget)
        {
            Rotator r = Rotation;
            r.Pitch = 12 * 65536 / 360;
            return r;
        }

        /// <summary>Hog2.FireCrab.AdjustToss: at Harry's location 30 below (unused: the wand tosses only spellEcto).</summary>
        public virtual Rotator AdjustToss(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget)
        {
            var h = DealingWith;
            if (this != (Actor)h)
            {
                Vector loc = LocationOf(h);
                loc.Z -= 30f;
                return ToRotator(loc - Location);
            }
            return Rotation;
        }

        /// <summary>
        /// Hog2.FireCrab.Tick: when the fire timer runs out — Harry within fAttackRange and a player can see the crab:
        /// next check after DelayBetweenAttacks + 1 and attack (bLookForHarry); else check again in 2 s.
        /// Not the original (co-op): the nearest player Harry is checked and becomes the target.
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            TimeUntilNextFire -= DeltaTime;
            if (TimeUntilNextFire < 0f)
            {
                var h = CoopTargets.Nearest(this);
                if (VSize(LocationOf(h) - Location) < fAttackRange && PlayerCanSeeMe())
                {
                    CoopTarget = h;
                    TimeUntilNextFire = DelayBetweenAttacks[(int)eCrabSize] + 1.0f;
                    if (bLookForHarry) GotoState("attackHarry");
                }
                else TimeUntilNextFire = 2.0f;
            }
        }

        /// <summary>
        /// Hog2.FireCrab.PawnAtStation: settles there (no more looking for Harry, a 50 uu tether), wanders
        /// (PatrolForHarry) and sends 'firecrabcounter'.
        /// </summary>
        public override void PawnAtStation()
        {
            bLookForHarry = false;
            vOriginalLoc = Location;
            WanderDistance = 50f;
            bOutsideOfTether = false;
            GotoState("PatrolForHarry");
            DealingWith?.ClientMessage("FireCrabCounter trigger");
            TriggerEvent("firecrabcounter", this, this);
        }

        static void Sel(Actor a, byte slot, int n, params string[] s)
        {
            int r = a.Rand(n);
            if (r < s.Length) a.PlaySound(s[r], slot);
        }

        /// <summary>state Hog2.FireCrab.PatrolForHarry.</summary>
        public partial class PatrolForHarry
        {
            /// <summary>Hog2.FireCrab.PatrolForHarry.Touch: a blocking actor counts as a wall (normal away from it).</summary>
            public override void Touch(Actor self, Actor other)
            {
                if (other.bBlockActors) self.HitWall(Normal(self.Location - other.Location), other);
            }

            /// <summary>Hog2.FireCrab.PatrolForHarry.Bump: as Touch.</summary>
            public override void Bump(Actor self, Actor other) => self.Touch(other);

            /// <summary>
            /// Hog2.FireCrab.PatrolForHarry.HitWall: back to OldLocation; new heading from the wall normal ±0.2 turn
            /// (FRand); TurnToNewDir.
            /// </summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (FireCrab)a;
                self.SetLocation(self.OldLocation);
                self.vMoveDir = new Vector(1f, 0f, 0f);
                self.vMoveDirRot = ToRotator(HitNormal);
                self.vMoveDirRot.Yaw = (int)(self.vMoveDirRot.Yaw + 65536.0f * (8.0f / 20.0f) / 2.0f * ((self.FRand() * 2.0f) - 1.0f));
                self.vMoveDirRot.Pitch = 0;
                self.vMoveDirRot.Roll = 0;
                self.vMoveDir = Rot(self.vMoveDir, self.vMoveDirRot);
                self.fRotVel = 0f;
                self.GotoState("TurnToNewDir");
            }

            /// <summary>
            /// Hog2.FireCrab.PatrolForHarry.Tick: random turn velocity (FRand, clamped ±500), heading and rotation; moves
            /// 60 uu/s with bMoveAround; every 0.5 s an idle sound (Rand(12)) and the tether check (outside: turn back);
            /// the fire timer (seen by a player: 4 + 3·FRand s and attack with bLookForHarry; else 2 + 2·FRand s).
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (FireCrab)a;
                self.fRotVel += DeltaTime * 1000.0f * (self.FRand() * 1.98f - 1.0f);
                self.fRotVel = self.fRotVel < -MAX_ROT_VEL ? -MAX_ROT_VEL : (self.fRotVel > MAX_ROT_VEL ? MAX_ROT_VEL : self.fRotVel);
                self.vMoveDirRot.Yaw = (int)(self.vMoveDirRot.Yaw + self.fRotVel);
                self.vMoveDir = ToVector(self.vMoveDirRot);
                self.SetRotation(self.vMoveDirRot);
                if (self.bMoveAround) self.MoveSmooth(self.vMoveDir * 60f * DeltaTime);
                self.TetherCheckTimer += DeltaTime;
                if (self.TetherCheckTimer > 0.5f)
                {
                    Sel(self, SoundSlot.None, 12, "HPSounds.firecrab_sfx.Fire_Crab_Idle_02", "HPSounds.firecrab_sfx.Fire_Crab_Idle_03",
                        "HPSounds.firecrab_sfx.Fire_Crab_Idle_04", "HPSounds.firecrab_sfx.Fire_Crab_Idle_05", "HPSounds.firecrab_sfx.Fire_Crab_Idle_06");
                    self.TetherCheckTimer = 0f;
                    if (VSize(self.Location - self.vOriginalLoc) > self.WanderDistance)
                    {
                        if (!self.bOutsideOfTether)
                        {
                            self.bOutsideOfTether = true;
                            self.vMoveDir = Normal(self.vOriginalLoc - self.Location);
                            self.vMoveDir.Z = 0f;
                            self.vMoveDirRot = ToRotator(self.vMoveDir);
                            self.GotoState("TurnToNewDir");
                            self.fRotVel = 0f;
                        }
                    }
                    else self.bOutsideOfTether = false;
                }
                self.TimeUntilNextFire -= DeltaTime;
                if (self.TimeUntilNextFire < 0f)
                {
                    if (self.PlayerCanSeeMe())
                    {
                        self.TimeUntilNextFire = 4.0f + self.FRand() * 3.0f;
                        if (self.bLookForHarry) { self.CoopTarget = CoopTargets.Nearest(self); self.GotoState("attackHarry"); }
                    }
                    else self.TimeUntilNextFire = 2.0f + self.FRand() * 2.0f;
                }
            }

            static readonly string[] _labels = { "Begin", "actionloop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (FireCrab)a;
                switch (pc)
                {
                    case 0: self.AirSpeed = 500f; self.LoopAnim("Walk"); goto case 1;
                    case 1: self.Sleep(1f); return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.FireCrab.stateAsleep: breathe; every second, attack when Harry is within fWakeupDistance (co-op: the nearest).</summary>
        public partial class stateAsleep
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (FireCrab)a;
                switch (pc)
                {
                    case 0: self.LoopAnim("breath"); self.Sleep(1.0f); return 100;
                    case 100:
                    {
                        var h = CoopTargets.Nearest(self);
                        if (VSize(LocationOf(h) - self.Location) < self.fWakeupDistance)
                        {
                            self.CoopTarget = h;
                            self.GotoState("attackHarry");
                            return Stop;
                        }
                        goto case 0;
                    }
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.FireCrab.stateHitBySpell.</summary>
        public partial class stateHitBySpell
        {
            /// <summary>Hog2.FireCrab.stateHitBySpell.Tick: nothing (no fire checks).</summary>
            public override void Tick(Actor self, float DeltaTime) { }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hog2.FireCrab.stateHitBySpell code: stop; 'attack'/'throwobject2' twice; next fire after the delay; back to patrolling.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (FireCrab)a;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.PlayAnim("attack"); self.FinishAnim(); return 100;
                    case 100: self.PlayAnim("throwobject2"); self.FinishAnim(); return 101;
                    case 101: self.PlayAnim("attack"); self.FinishAnim(); return 102;
                    case 102: self.PlayAnim("throwobject2"); self.FinishAnim(); return 103;
                    case 103:
                        self.TimeUntilNextFire = self.DelayBetweenAttacks[(int)self.eCrabSize] + 1.0f;
                        self.GotoState(self.bFollowPatrolPoints ? "patrol" : "PatrolForHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.FireCrab.DoFlip.</summary>
        public partial class DoFlip
        {
            /// <summary>Hog2.FireCrab.DoFlip.Tick: slide along vnExtraSlideVelocity at fExtraSlideSpeed, slowing 250/s to 0.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (FireCrab)a;
                self.MoveSmooth(self.vnExtraSlideVelocity * self.fExtraSlideSpeed * DeltaTime);
                self.fExtraSlideSpeed -= 250f * DeltaTime;
                if (self.fExtraSlideSpeed < 0f) self.fExtraSlideSpeed = 0f;
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.FireCrab.DoFlip code: stop; 'flipover'; a dazed sound (Rand(2)); 'idleonback' for fTimeSpentOnBack;
            /// 'flipback'; breathe; next fire after the delay; back to patrolling.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (FireCrab)a;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.LoopAnim("flipover");
                        self.FinishAnim();
                        return 100;
                    case 100:
                        switch (self.Rand(2))
                        {
                            case 0: self.PlaySound("HPSounds.firecrab_sfx.Fire_Crab_Dazed_01", SoundSlot.None); break;
                            case 1: self.PlaySound("HPSounds.firecrab_sfx.Fire_Crab_Dazed_02", SoundSlot.None); break;
                        }
                        self.LoopAnim("idleonback");
                        self.Sleep(self.fTimeSpentOnBack);
                        return 101;
                    case 101: self.LoopAnim("flipback"); self.FinishAnim(); return 102;
                    case 102:
                        self.LoopAnim("breath");
                        self.TimeUntilNextFire = self.DelayBetweenAttacks[(int)self.eCrabSize] + 1.0f;
                        self.GotoState(self.bFollowPatrolPoints ? "patrol" : "PatrolForHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.FireCrab.TurnToNewDir: breathe; after 0.5 s turn to vMoveDir; PatrolForHarry.</summary>
        public partial class TurnToNewDir
        {
            /// <summary>Hog2.FireCrab.TurnToNewDir.Tick: nothing.</summary>
            public override void Tick(Actor self, float DeltaTime) { }

            static readonly string[] _labels = { "begin", "wait" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (FireCrab)a;
                switch (pc)
                {
                    case 0: self.LoopAnim("breath"); goto case 1;
                    case 1: self.Sleep(0.5f); return 100;
                    case 100: self.TurnTo(self.Location + self.vMoveDir); return 101;
                    case 101: self.GotoState("PatrolForHarry"); return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.FireCrab.attackHarry.</summary>
        public partial class attackHarry
        {
            /// <summary>Hog2.FireCrab.attackHarry.Tick: nothing.</summary>
            public override void Tick(Actor self, float DeltaTime) { }

            static readonly string[] _labels = { "begin", "wait" };
            public override string[] Labels => _labels;

            /// <summary>Hog2.FireCrab.attackHarry code: the see-Harry sound; breathe, stop; turn its back to Harry; 0.05 s; throwing.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (FireCrab)a;
                switch (pc)
                {
                    case 0:
                        self.PlaySound("HPSounds.firecrab_sfx.Fire_Crab_SeeHarry", SoundSlot.None);
                        self.LoopAnim("breath");
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        goto case 1;
                    case 1:
                        self.TurnTo(self.Location + self.Location - LocationOf(self.DealingWith));
                        return 100;
                    case 100: self.Sleep(0.05f); return 101;
                    case 101: self.GotoState("throwing"); return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.FireCrab.throwing.</summary>
        public partial class throwing
        {
            /// <summary>Hog2.FireCrab.throwing.Tick: nothing.</summary>
            public override void Tick(Actor self, float DeltaTime) { }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.FireCrab.throwing code: 3 + Rand(2) shots when Rand(4) == 0, else 1; per shot: back to Harry, 'attack',
            /// a blast sound (Rand(3)), turn round, cast (no target), turn back, 'throwobject2'. Then face its heading
            /// again (or its patrol point) and patrol.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (FireCrab)a;
                switch (pc)
                {
                    case 0:
                        if (self.Rand(4) == 0) self.NumShots = 3 + self.Rand(2);
                        else self.NumShots = 1;
                        goto case 10;
                    case 10: // while (NumShots > 0)
                        if (self.NumShots > 0)
                        {
                            self.TurnTo(self.Location + (self.Location - LocationOf(self.DealingWith)));
                            return 11;
                        }
                        goto case 20;
                    case 11: self.LoopAnim("attack"); self.FinishAnim(); return 12;
                    case 12:
                        Sel(self, SoundSlot.None, 3, "HPSounds.firecrab_sfx.Fire_Crab_Blast_07", "HPSounds.firecrab_sfx.Fire_Crab_Blast_08", "HPSounds.firecrab_sfx.Fire_Crab_Blast_09");
                        self.Target = self.DealingWith;
                        self.SetRotation(self.Rotation + new Rotator(0, 32768, 0));
                        (self.Weapon as baseWand)?.CastSpell(null);
                        self.SetRotation(self.Rotation + new Rotator(0, 32768, 0));
                        self.LoopAnim("throwobject2");
                        self.FinishAnim();
                        return 13;
                    case 13:
                        self.NumShots--;
                        goto case 10;
                    case 20:
                        self.TurnTo(self.Location + self.vMoveDir);
                        return 21;
                    case 21:
                        self.vMoveDirRot = self.Rotation;
                        self.vMoveDir = ToVector(self.vMoveDirRot);
                        if (self.bFollowPatrolPoints)
                        {
                            self.TurnTo(LocationOf(self.navP));
                            return 22;
                        }
                        self.GotoState("PatrolForHarry");
                        return Stop;
                    case 22:
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.spellFire (work/hp1/src/HPBase/spellFire.uc), the fire crab's blast (M4.2): loops 'all'; flies
    /// from its rotation at Speed with 250 uu/s² gravity, its speed easing toward 100 uu/s; it burns a Harry it touches
    /// (5, any baseHarry) and dies with the hit/react particles; it never touches its caster.
    /// </summary>
    public partial class spellFire
    {
        /// <summary>HPBase.spellFire.PostBeginPlay: Super; loop 'all' at rate 2.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("all", 2.0f, 0.0f);
        }

        /// <summary>HPBase.spellFire.PlaySpellCastSound: the fire-crab attack sound (interact slot, volume 1, radius 2000).</summary>
        public override void PlaySpellCastSound() => PlaySound("HPSounds.critters2_sfx.firecrab_attack", SoundSlot.Interact, 1.0f, false, 2000.0f, 1f);

        /// <summary>auto state HPBase.spellFire.Flying.</summary>
        public partial class Flying
        {
            /// <summary>HPBase.spellFire.Flying.Tick: Super (the trail), then the speed eased toward 100: s2 = 100 + (s1 − 100) / (1 + 10·dt).</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (spellFire)a;
                self.Global_Tick(dtime);
                float tv = 100f;
                float s1 = VSize(self.Velocity);
                float s2 = tv + 1.0f / (1.0f + 10.0f * dtime) * (s1 - tv);
                self.Velocity *= s2 / s1;
            }

            /// <summary>
            /// HPBase.spellFire.Flying.ProcessTouch: never its instigator; a baseHarry takes 5; impact sound, hit and react
            /// particles (baseSpell.SpawnHitEffects does exactly these); destroy.
            /// </summary>
            public override void ProcessTouch(baseSpell self, Actor Other, Vector HitLocation)
            {
                if (Other is Pawn p && p == self.Instigator) return;
                if (Other is baseHarry) Other.TakeDamage(5, null, Vector.Zero, Vector.Zero, Name.None);
                self.SpawnHitEffects(Other, HitLocation);
                self.Destroy();
            }

            /// <summary>HPBase.spellFire.Flying.BeginState: velocity Speed along the rotation; acceleration 250 down.</summary>
            public override void BeginState(Actor a)
            {
                var self = (spellFire)a;
                self.Velocity = ToVector(self.Rotation) * self.Speed;
                self.Acceleration = new Vector(0f, 0f, -250f);
            }
        }
    }
}
