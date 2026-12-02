using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hog2
{
    /// <summary>
    /// Hand port of Hog2.VenomousTent2 (work/hp1/src/Hog2/VenomousTent2.uc), the lunging venomous tentacula (M4.2):
    /// stateActive counts fWaitTimer up to the current timing entry's period and lunges (stateLunge: 'attack' at the
    /// entry's anim speed, a Rand attack sound, after fHeadExtendTime the full mouth check, then the next timing entry);
    /// every 0.07 s the close check next to the body hurts Harry (iVTDamageAmount). Incendio wilts a small one
    /// (stateWiltAndComeBack, collision off while wilted) and stuns a large one (stateStunRetract → stateStunned →
    /// stateStunGoBackOut). It turns toward Harry within ±DegreeRotateRange of its placed yaw (PHYS_Rotating).
    /// Not the original (co-op, M4.2 §0): "Harry" is every player Harry for the hit checks and the nearest one for the
    /// turn (CoopTargets); with one player it is the original's playerHarry.
    /// </summary>
    public partial class VenomousTent2
    {
        /// <summary>
        /// Hog2.VenomousTent2.PostBeginPlay (no Super): loop the idle anim, fWaitTimer = −fStartDelay, remember the yaw and
        /// the turn range in rotation units; an individually targetable one hands its target role to a VenTent2Head.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            if (!idleAnimName.IsNone) LoopAnim(idleAnimName);
            else LoopAnim("idle");
            fWaitTimer = -fStartDelay;
            OriginalYaw = Rotation.Yaw;
            RotateRange = DegreeRotateRange * 65536 / 360;
            if (bIndividuallyTargetable)
            {
                eVulnerableToSpell = ESpellType.SPELL_None;
                bProjTarget = false;
                aHead = (VenTent2Head)Spawn(typeof(VenTent2Head), this);
                // aHead.AttachToOwner('Bone_Tent11'): KW native bone attachment — not ported (no HP1 map sets
                // bIndividuallyTargetable, so the head is never spawned in the shipped levels).
            }
            bFirstHit = true;
        }

        /// <summary>Hog2.VenomousTent2.Trigger: the next stateActive tick handles it like an Incendio hit.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => bGotoIdleState = true;

        /// <summary>
        /// Hog2.VenomousTent2.Tick: the close check every 0.07 s; while lunging or active, DesiredRotation toward Harry
        /// (pitch/roll 0), the yaw clamped to OriginalYaw ± RotateRange.
        /// </summary>
        public override void Global_Tick(float dtime)
        {
            fCloseRangeCheckTimer += dtime;
            if (fCloseRangeCheckTimer >= 0.07f)
            {
                fCloseRangeCheckTimer = 0f;
                CheckForHarryHit(false);
            }
            if (IsInState("stateLunge") || IsInState("stateActive"))
            {
                var target = CoopTargets.Nearest(this); // Not the original (co-op): the nearest Harry, else playerHarry
                Rotator r = ToRotator(LocationOf(target) - Location);
                r.Pitch = 0;
                r.Roll = 0;
                int YawDiff = (r.Yaw - OriginalYaw) & 0xFFFF;
                if (YawDiff < 32768)
                {
                    if (YawDiff > RotateRange) r.Yaw = OriginalYaw + RotateRange;
                }
                else
                {
                    if (YawDiff < 0xFFFF - RotateRange) r.Yaw = OriginalYaw - RotateRange;
                }
                DesiredRotation = r;
            }
        }

        /// <summary>Hog2.VenomousTent2.SendTrigger: trigger every actor tagged Event.</summary>
        public virtual void SendTrigger()
        {
            if (!Event.IsNone)
                foreach (var A in AllActors<Actor>(Event)) A.Trigger(this, this);
        }

        /// <summary>
        /// Hog2.VenomousTent2.HandleIncendioSpell: the first hit sends the Event. Small: ouch (Rand(2)), StunTimer +=
        /// WiltTime (max WiltTimeMax), wilt sound and stateWiltAndComeBack unless already wilting. Large: ouch (Rand(3));
        /// stunned → StunTimer += StunTime (max StunTimeMax), else unless retracting the (small) wilt sound and
        /// stateStunRetract. Volumes RandRange(0.8, 1) and pitches RandRange(0.8, 1.1) in that order.
        /// </summary>
        public override void Global_HandleIncendioSpell()
        {
            if (bFirstHit)
            {
                bFirstHit = false;
                SendTrigger();
            }
            if (eVTType == enumVTType.VTTYPE_SMALL)
            {
                switch (Rand(2))
                {
                    case 0: TmpSound = "HPSounds.critters2_sfx.VT_small_ouch1"; break;
                    case 1: TmpSound = "HPSounds.critters2_sfx.VT_small_ouch2"; break;
                }
                PlayRand(TmpSound);
                StunTimer = UMath.FMin(StunTimer + WiltTime, WiltTimeMax);
                if (!IsInState("stateWiltAndComeBack"))
                {
                    PlayRand("HPSounds.critters2_sfx.VT_small_wilt");
                    GotoState("stateWiltAndComeBack");
                }
            }
            else
            {
                switch (Rand(3))
                {
                    case 0: TmpSound = "HPSounds.critters2_sfx.VT_big_ouch1"; break;
                    case 1: TmpSound = "HPSounds.critters2_sfx.VT_big_ouch2"; break;
                    case 2: TmpSound = "HPSounds.critters2_sfx.VT_big_ouch3"; break;
                }
                PlayRand(TmpSound);
                if (IsInState("stateStunned"))
                {
                    StunTimer = UMath.FMin(StunTimer + StunTime, StunTimeMax);
                }
                else if (!IsInState("stateStunRetract"))
                {
                    PlayRand("HPSounds.critters2_sfx.VT_small_wilt");
                    GotoState("stateStunRetract");
                }
            }
        }

        /// <summary>PlaySound(snd, SLOT_None, RandRange(0.8, 1.0), Pitch RandRange(0.8, 1.1)) as the VT functions write it.</summary>
        internal void PlayRand(ObjRef snd)
        {
            float vol = RandRange(0.8f, 1.0f);
            float pitch = RandRange(0.8f, 1.1f);
            PlaySound(snd, SoundSlot.None, vol, false, null, pitch);
        }

        /// <summary>Hog2.VenomousTent2.TakeDamage: nothing.</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        /// <summary>
        /// Hog2.VenomousTent2.CheckForHarryHit: the full lunge check hurts Harry within fAttackRadiusFromMouth·DrawScale of
        /// the mouth (fAttackDistanceToMouth along the facing, 25 up, all ·DrawScale) or of 0.6 of that offset; the close
        /// check (not while wilting) within fIdleRadiusFromMouth·DrawScale of a point just in front of the body (20 up).
        /// A Harry in state 'hit' is not hurt again. Not the original (co-op): every player Harry is checked.
        /// </summary>
        public virtual void CheckForHarryHit(bool bFullLungeCheck)
        {
            Vector v = ToVector(Rotation);
            if (bFullLungeCheck)
            {
                Vector v2 = v * fAttackDistanceToMouth * DrawScale;
                v2 += new Vector(0f, 0f, 25f) * DrawScale;
                foreach (var h in CoopTargets.PlayerHarrys(this))
                {
                    if (VSize(Location + v2 - h.Location) < fAttackRadiusFromMouth * DrawScale
                        || VSize(Location + (v2 * 0.6f) - h.Location) < fAttackRadiusFromMouth * DrawScale)
                    {
                        if (!h.IsInState("hit")) h.TakeDamage(iVTDamageAmount, null, Location, Vector.Zero, Name.None);
                    }
                }
            }
            else
            {
                if (!IsInState("stateWiltAndComeBack"))
                {
                    Vector v2 = v * (CollisionRadius + fIdleRadiusFromMouth * DrawScale + fIdleAttackDistanceToMouth * DrawScale);
                    v2 += Vec(0f, 0f, 20f) * DrawScale;
                    foreach (var h in CoopTargets.PlayerHarrys(this))
                    {
                        if (VSize(Location + v2 - h.Location) < fIdleRadiusFromMouth * DrawScale)
                        {
                            if (!h.IsInState("hit")) h.TakeDamage(iVTDamageAmount, null, Location, Vector.Zero, Name.None);
                        }
                    }
                }
            }
        }

        /// <summary>state Hog2.VenomousTent2.stateIdle (entered by nothing in the shipped script): loop 'idle', sleep.</summary>
        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin", "actionloop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.LoopAnim("idle"); goto case 1;
                    case 1: a.Sleep(1f); return 1;
                }
                return Stop;
            }
        }

        /// <summary>auto state Hog2.VenomousTent2.stateActive.</summary>
        public partial class stateActive
        {
            /// <summary>Hog2.VenomousTent2.stateActive.Touch: a debug message to Harry only.</summary>
            public override void Touch(Actor self, Actor Other) => ((VenomousTent2)self).PlayerHarry?.ClientMessage(self + ":touch");

            /// <summary>Hog2.VenomousTent2.stateActive.HitWall: nothing.</summary>
            public override void HitWall(Actor self, Vector HitNormal, Actor Wall) { }

            /// <summary>
            /// Hog2.VenomousTent2.stateActive.Tick: global tick; a pending Trigger is handled as an Incendio hit; else when
            /// fWaitTimer passes the current period it is reduced by it (zeroed if still above) and the tentacula lunges.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (VenomousTent2)a;
                self.Global_Tick(DeltaTime);
                self.fWaitTimer += DeltaTime;
                if (self.bGotoIdleState)
                {
                    self.bGotoIdleState = false;
                    self.HandleIncendioSpell();
                }
                else
                {
                    float period = self.timingData[self.iTimingDataIdx].fPeriod;
                    if (self.fWaitTimer > period)
                    {
                        self.fWaitTimer -= period;
                        if (self.fWaitTimer >= self.timingData[self.iTimingDataIdx].fPeriod) self.fWaitTimer = 0f;
                        self.GotoState("stateLunge");
                    }
                }
            }

            static readonly string[] _labels = { "Begin", "actionloop" };
            public override string[] Labels => _labels;

            /// <summary>Hog2.VenomousTent2.stateActive code: AirSpeed 500, loop the idle anim, sleep forever.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (VenomousTent2)a;
                switch (pc)
                {
                    case 0:
                        self.AirSpeed = 500f;
                        if (!self.idleAnimName.IsNone) self.LoopAnim(self.idleAnimName);
                        else self.LoopAnim("idle");
                        goto case 1;
                    case 1: self.Sleep(1f); return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.VenomousTent2.stateLunge.</summary>
        public partial class stateLunge
        {
            /// <summary>Hog2.VenomousTent2.stateLunge.Tick: global tick; fWaitTimer keeps counting.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (VenomousTent2)a;
                self.Global_Tick(DeltaTime);
                self.fWaitTimer += DeltaTime;
            }

            static readonly string[] _labels = { "Begin", "actionloop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.VenomousTent2.stateLunge code: 'attack' looped at the entry's anim speed (0 → 1), an attack sound
            /// (small Rand(5), large Rand(3)); sleep fHeadExtendTime / speed, the full check, finish the anim, next timing
            /// entry (wraps at 6 or at a zero anim speed after the first), back to stateActive.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (VenomousTent2)a;
                switch (pc)
                {
                    case 0:
                        self.fAnimSpeed = self.timingData[self.iTimingDataIdx].fAnimSpeed;
                        if (self.fAnimSpeed == 0f) self.fAnimSpeed = 1f;
                        self.LoopAnim("attack", self.fAnimSpeed);
                        if (self.eVTType == enumVTType.VTTYPE_SMALL)
                        {
                            switch (self.Rand(5))
                            {
                                case 0: self.TmpSound = "HPSounds.critters2_sfx.VT_small_attack1"; break;
                                case 1: self.TmpSound = "HPSounds.critters2_sfx.VT_small_attack2"; break;
                                case 2: self.TmpSound = "HPSounds.critters2_sfx.VT_small_attack3"; break;
                                case 3: self.TmpSound = "HPSounds.critters2_sfx.VT_small_attack4"; break;
                                case 4: self.TmpSound = "HPSounds.critters2_sfx.VT_small_attack5"; break;
                            }
                        }
                        else
                        {
                            switch (self.Rand(3))
                            {
                                case 0: self.TmpSound = "HPSounds.critters2_sfx.VT_big_attack1"; break;
                                case 1: self.TmpSound = "HPSounds.critters2_sfx.VT_big_attack2"; break;
                                case 2: self.TmpSound = "HPSounds.critters2_sfx.VT_big_attack3"; break;
                            }
                        }
                        self.PlayRand(self.TmpSound);
                        goto case 1;
                    case 1: // actionloop:
                        self.Sleep(self.fHeadExtendTime / self.fAnimSpeed);
                        return 100;
                    case 100:
                        self.CheckForHarryHit(true);
                        self.FinishAnim();
                        return 101;
                    case 101:
                        self.iTimingDataIdx++;
                        if (self.iTimingDataIdx >= VT_NUM_TIMING_DATA) self.iTimingDataIdx = 0;
                        if (self.timingData[self.iTimingDataIdx].fAnimSpeed == 0f && self.iTimingDataIdx > 0) self.iTimingDataIdx = 0;
                        self.GotoState("stateActive");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.VenomousTent2.stateWiltAndComeBack.</summary>
        public partial class stateWiltAndComeBack
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.VenomousTent2.stateWiltAndComeBack code: (debug message) 'stun', collision off; loop 'stunned' in 0.5 s
            /// steps while StunTimer &gt; 0; 'wakeup', collision (actors, not blocking, players), stateActive.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (VenomousTent2)a;
                switch (pc)
                {
                    case 0:
                        self.PlayerHarry?.ClientMessage("stateWiltAndComeBack");
                        self.PlayAnim("stun", 1f, 1.0f);
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.SetCollision(false, false, false);
                        goto case 1;
                    case 1: // Loop:
                        self.LoopAnim("stunned");
                        self.Sleep(0.5f);
                        return 101;
                    case 101:
                        self.StunTimer -= 0.5f;
                        if (self.StunTimer > 0f) goto case 1;
                        self.PlayAnim("wakeup");
                        self.FinishAnim();
                        return 102;
                    case 102:
                        self.SetCollision(true, false, true);
                        self.GotoState("stateActive");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.VenomousTent2.stateStunRetract: 'stun', StunTimer = StunTime, stateStunned.</summary>
        public partial class stateStunRetract
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (VenomousTent2)a;
                switch (pc)
                {
                    case 0: self.PlayAnim("stun", 1f, 1.0f); self.FinishAnim(); return 100;
                    case 100: self.StunTimer = self.StunTime; self.GotoState("stateStunned"); return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.VenomousTent2.stateStunned: loop 'stunned' in 0.5 s steps while StunTimer &gt; 0, then go back out.</summary>
        public partial class stateStunned
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (VenomousTent2)a;
                switch (pc)
                {
                    case 0: self.LoopAnim("stunned"); self.Sleep(0.5f); return 100;
                    case 100:
                        self.StunTimer -= 0.5f;
                        if (self.StunTimer > 0f) goto case 0;
                        self.GotoState("stateStunGoBackOut");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.VenomousTent2.stateStunGoBackOut: 'wakeup', then stateActive.</summary>
        public partial class stateStunGoBackOut
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (VenomousTent2)a;
                switch (pc)
                {
                    case 0: self.PlayAnim("wakeup"); self.FinishAnim(); return 100;
                    case 100: self.GotoState("stateActive"); return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of Hog2.VenTent2Head (work/hp1/src/Hog2/VenTent2Head.uc): an individually targetable tentacula's head.</summary>
    public partial class VenTent2Head
    {
        /// <summary>Hog2.VenTent2Head.HandleIncendioSpell: hands the hit to its owner tentacula.</summary>
        public override void Global_HandleIncendioSpell() => (Owner as VenomousTent2)?.HandleIncendioSpell();
    }

    /// <summary>
    /// Hand port of Hog2.VenomousTent1 (work/hp1/src/Hog2/VenomousTent1.uc), the non-lunging tentacula (M4.2): its
    /// bump hurts Harry 5 and stops him; Incendio passes the hit to the linked (or near) VenomousTent2s and wilts or
    /// stuns it (all states play 'idle' — the original has no wilt animations for it).
    /// Not the original (co-op, M4.2 §0): any player Harry bumping it is hurt.
    /// </summary>
    public partial class VenomousTent1
    {
        /// <summary>Hog2.VenomousTent1.PostBeginPlay: empty (no Super).</summary>
        public override void Global_PostBeginPlay() { }

        /// <summary>
        /// Hog2.VenomousTent1.HandleIncendioSpell: every VenomousTent2 with the same link name (or, without one, within
        /// fAffectVT2sInThisRange) takes the hit too; then the small one wilts (StunTimer += WiltTime, max WiltTimeMax),
        /// the large one is stunned (or its stun extended).
        /// </summary>
        public override void Global_HandleIncendioSpell()
        {
            foreach (var a in AllActors<VenomousTent2>())
            {
                if (VT_1_2_LinkName.IsNone)
                {
                    if (VSize(a.Location - Location) < fAffectVT2sInThisRange) a.HandleIncendioSpell();
                }
                else if (a.VT_1_2_LinkName == VT_1_2_LinkName)
                {
                    a.HandleIncendioSpell();
                }
            }
            if (eVTType == VenomousTent2.enumVTType.VTTYPE_SMALL)
            {
                StunTimer = UMath.FMin(StunTimer + WiltTime, WiltTimeMax);
                if (!IsInState("stateWiltAndComeBack")) GotoState("stateWiltAndComeBack");
            }
            else
            {
                if (IsInState("stateStunned")) StunTimer = UMath.FMin(StunTimer + StunTime, StunTimeMax);
                else if (!IsInState("stateStunRetract")) GotoState("stateStunRetract");
            }
        }

        /// <summary>auto state Hog2.VenomousTent1.patrol.</summary>
        public new partial class patrol
        {
            /// <summary>
            /// Hog2.VenomousTent1.patrol.Bump: Harry (not in 'hit') takes 5 and stops (velocity and acceleration zeroed).
            /// Not the original (co-op): any player Harry.
            /// </summary>
            public override void Bump(Actor a, Actor other)
            {
                var self = (VenomousTent1)a;
                if (!CoopTargets.IsPlayerHarry(self, other)) return;
                var h = (baseHarry)other;
                h.ClientMessage(self + ":touch");
                if (!h.IsInState("hit"))
                {
                    h.TakeDamage(5, null, self.Location, Vector.Zero, Name.None);
                    h.Velocity = Vector.Zero;
                    h.Acceleration = Vector.Zero;
                }
            }

            static readonly string[] _labels = { "Begin", "actionloop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (VenomousTent1)a;
                switch (pc)
                {
                    case 0:
                        self.AirSpeed = 500f;
                        if (!self.idleAnimName.IsNone) self.LoopAnim(self.idleAnimName);
                        else self.LoopAnim("idle");
                        goto case 1;
                    case 1: self.Sleep(1f); return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.VenomousTent1.stateWiltAndComeBack: 'idle', collision off; wait out StunTimer in 0.5 s steps; collision back, patrol.</summary>
        public partial class stateWiltAndComeBack
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (VenomousTent1)a;
                switch (pc)
                {
                    case 0: self.PlayAnim("idle", 1f, 1.0f); self.FinishAnim(); return 100;
                    case 100: self.SetCollision(false, false, false); goto case 1;
                    case 1: self.LoopAnim("idle"); self.Sleep(0.5f); return 101;
                    case 101:
                        self.StunTimer -= 0.5f;
                        if (self.StunTimer > 0f) goto case 1;
                        self.PlayAnim("idle");
                        self.FinishAnim();
                        return 102;
                    case 102:
                        self.SetCollision(true, false, true);
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.VenomousTent1.stateStunRetract: 'idle', StunTimer = StunTime, stateStunned.</summary>
        public partial class stateStunRetract
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (VenomousTent1)a;
                switch (pc)
                {
                    case 0: self.PlayAnim("idle", 1f, 1.0f); self.FinishAnim(); return 100;
                    case 100: self.StunTimer = self.StunTime; self.GotoState("stateStunned"); return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.VenomousTent1.stateStunned: loop 'idle' in 0.5 s steps while StunTimer &gt; 0, then go back out.</summary>
        public partial class stateStunned
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (VenomousTent1)a;
                switch (pc)
                {
                    case 0: self.LoopAnim("idle"); self.Sleep(0.5f); return 100;
                    case 100:
                        self.StunTimer -= 0.5f;
                        if (self.StunTimer > 0f) goto case 0;
                        self.GotoState("stateStunGoBackOut");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.VenomousTent1.stateStunGoBackOut: 'idle', then patrol.</summary>
        public partial class stateStunGoBackOut
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (VenomousTent1)a;
                switch (pc)
                {
                    case 0: self.PlayAnim("idle"); self.FinishAnim(); return 100;
                    case 100: self.GotoState("patrol"); return Stop;
                }
                return Stop;
            }
        }
    }
}
