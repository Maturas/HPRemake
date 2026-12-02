using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;
using static HP.Sim.UStr;

// H2.8: Ch3Diffindo's Venomous Tentacula — hgame.Tentacula (a bulb with NumLimbs limbs on its Attach_0n bones: within
// AttachRaduis it attaches them, turns its closest limb towards a Harry within TooClose, and bumping the bulb hurts him;
// Diffindo on the bulb stuns every limb), hgame.TentaculaLimb (idle / attack the Harry in reach with the Attack anim; the
// limb's head box hurts him on touch; stunned → wilts → wakes; its spell box cut by Diffindo kills it), hgame.TentaculaSpell
// (the limb's Diffindo target on 'Bone_Tent04') and hgame.GenericColObj (a hidden collision box that forwards touches and
// Flipendo to its owner). The limbs and boxes ride bones through HP.Sim's KW-v79 bone trailer (Actor.AttachToOwner,
// physTrailerKwV79). The random idle/stun times and sounds draw the random stream (H2.5 open item).

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.Tentacula.</summary>
    public partial class Tentacula
    {
        static readonly string[] _begin = { "Begin" };

        /// <summary>Spawn(class) with no owner: HP2's AActor::execSpawn (Engine.dll!0x11b0a0) defaults SpawnOwner to None
        /// (golden ch3_tentacula: the limbs and spell boxes start ownerless, so an unattached limb attacks on its own).
        /// HP.Sim's Actor.Spawn defaults the owner to the spawner — an open item for every port (H2.8 §5).</summary>
        Actor SpawnUnowned(System.Type cls) => XLevel.SpawnActor(cls, null, default, Location, Rotation, this as Pawn ?? Instigator);

        public virtual Name GetBoneName(int Index) => ToName("Attach_0" + Index);

        public virtual void MyAttachActor(Actor A, Actor aOwner, Name Bone)
        {
            A.SetOwner(aOwner);
            A.AttachToOwner(Bone);
        }

        public virtual void MyDeattachActor(Actor A)
        {
            A.SetPhysics(EPhysics.PHYS_None);
            A.AnimBone = 0;
            A.SetOwner(null);
        }

        /// <summary>Limb I onto its bone (collision off while attaching), its spell box on 'Bone_Tent04', its head box on
        /// 'Head' (18 × 8 × Scale, colliding with the world).</summary>
        public virtual void AttachLimb(int I)
        {
            var l = limbs[I];
            if (l == null || !l.bGood) return;
            SetCollision(false, false, false);
            l.DamageToHarry = LimbDamageToHarry;
            l.SetPhysics(EPhysics.PHYS_Falling);
            l.SetCollision(false, false, false);
            MyAttachActor(l, this, bName[I]);
            if (l.spellBox != null)
            {
                l.spellBox.SetCollision(false, false, false);
                MyAttachActor(l.spellBox, l, "Bone_Tent04");
            }
            if (l.headBox != null) MyAttachActor(l.headBox, l, "Head");
            SetCollision(true, true, true);
            l.spellBox?.SetCollision(true, true, true);
            if (l.headBox != null)
            {
                l.headBox.SetCollisionSize(18f * Scale, 8f * Scale);
                l.headBox.bCollideWorld = true;
            }
        }

        public virtual void AttachAllLimbs()
        {
            for (int I = 0; I < NumLimbs; I++) AttachLimb(I);
            // PlayerHarry.ClientMessage("Attach..."): a console debug line in the original (no effect here).
            bHasGoodLimbs = true;
        }

        public virtual void DeAttachLimb(int I)
        {
            var l = limbs[I];
            if (l == null || !l.bGood) return;
            MyDeattachActor(l);
            if (l.spellBox != null) MyDeattachActor(l.spellBox);
            if (l.headBox != null) MyDeattachActor(l.headBox);
        }

        public virtual void DeAttachAllLimbs()
        {
            for (int I = 0; I < NumLimbs; I++) DeAttachLimb(I);
            bHasGoodLimbs = false;
        }

        /// <summary>Scaled collision/speed/sight/draw scale; the camera; the limb bones and their yaw offsets by NumLimbs
        /// (1..4); each limb spawned (unattached, not colliding) with its spell box and its head box (owned by the bulb).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetCollisionSize(CollisionRadius * Scale, CollisionHeight * Scale);
            GroundSpeed *= Scale;
            SightRadius *= Scale;
            DrawScale *= Scale;
            foreach (var cam in AllActors<BaseCam>()) Camera = cam;
            if (NumLimbs < 0) NumLimbs = 1;
            if (NumLimbs > 4) NumLimbs = 4;
            bName[0] = GetBoneName(0);
            rYaw[0] = 0f;
            switch (NumLimbs)
            {
                case 1:
                    break;
                case 2:
                    bName[1] = GetBoneName(4);
                    rYaw[1] = 8192f * 4;
                    break;
                case 3:
                    bName[1] = GetBoneName(3);
                    bName[2] = GetBoneName(5);
                    rYaw[1] = 8192f * 5;
                    rYaw[2] = 8192f * 3;
                    break;
                default:
                    bName[1] = GetBoneName(2);
                    bName[2] = GetBoneName(4);
                    bName[3] = GetBoneName(6);
                    rYaw[1] = 8192f * 6;
                    rYaw[2] = 8192f * 4;
                    rYaw[3] = 8192f * 2;
                    break;
            }
            for (int I = 0; I < NumLimbs; I++)
            {
                var l = limbs[I] = SpawnUnowned(typeof(TentaculaLimb)) as TentaculaLimb;
                // Accessed None in the original when the spawn fails; skipped here.
                if (l == null) continue;
                l.SightRadius *= Scale;
                l.DrawScale *= Scale;
                l.TooClose = TooClose * Scale;
                l.relYaw = rYaw[I];
                l.SetPhysics(EPhysics.PHYS_None);
                l.SetCollision(false, false, false);
                l.spellBox = SpawnUnowned(typeof(TentaculaSpell)) as TentaculaSpell;
                if (l.spellBox != null)
                {
                    l.MinIdleTime = LimbTimeIdle.Min;
                    l.MaxIdleTime = LimbTimeIdle.Max;
                    l.MinStunnedTime = LimbTimeStunned.Min;
                    l.MaxStunnedTime = LimbTimeStunned.Max;
                    l.spellBox.SetCollision(false, false, false);
                }
                l.headBox = Spawn(typeof(GenericColObj), this) as GenericColObj;
            }
        }

        static bool Gone(TentaculaLimb l) => l.GetStateName() == "stateTwitch" || l.GetStateName() == "stateDie";

        public virtual bool HasLimbs()
        {
            for (int I = 0; I < NumLimbs; I++)
                if (!Gone(limbs[I])) return true;
            return false;
        }

        /// <summary>The live limb whose direction (the bulb's yaw + relYaw) is nearest Harry's; AttackLimb.</summary>
        public virtual int ClosestLimb()
        {
            var v1 = PlayerHarry.Location - Location;
            v1.Z = 0f;
            float maxcos = -2f;
            int maxi = -1;
            for (int I = 0; I < NumLimbs; I++)
            {
                if (Gone(limbs[I])) continue;
                var R = new Rotator(0, Rotation.Yaw + (int)limbs[I].relYaw, 0);
                float Cos = Dot(R.Vector(), v1) / VSize(v1);
                if (Cos > maxcos)
                {
                    maxcos = Cos;
                    maxi = I;
                }
            }
            AttackLimb = maxi >= 0 ? limbs[maxi] : null;
            return maxi;
        }

        /// <summary>Diffindo on the bulb: an ouch; every limb not already stunned/waking/dead is stunned; the bulb too.</summary>
        public override bool Global_HandleSpellDiffindo(baseSpell spell, Vector vHitLocation)
        {
            PlaySoundOuch();
            for (int I = 0; I < NumLimbs; I++)
            {
                var s = limbs[I].GetStateName();
                if (s == "stateStun" || s == "stateStunned" || s == "stateWake" || s == "stateDie" || s == "stateTwitch") continue;
                limbs[I].GotoState("stateStun");
            }
            GotoState("stateStun");
            return true;
        }

        public virtual void PlaySoundAngry()
        {
            if (Rand(5) == 0) PlaySound(new ObjRef("HPSounds.Critters_sfx.VT_big_idle_angry"));
        }

        public virtual void PlaySoundOuch()
        {
            switch (Rand(3))
            {
                case 0: PlaySound(new ObjRef("HPSounds.Critters_sfx.VT_big_ouch1")); break;
                case 1: PlaySound(new ObjRef("HPSounds.Critters_sfx.VT_big_ouch2")); break;
                case 2: PlaySound(new ObjRef("HPSounds.Critters_sfx.VT_big_ouch3")); break;
            }
        }

        /// <summary>Harry bumping the bulb (not stunned) loses BulbDamageToHarry, at most every 0.2 s.</summary>
        public override void Global_Bump(Actor Other)
        {
            if (!(Other is harry h)) return;
            if (GetStateName() == "stateStun") return;
            if (HarryDamageTimer > 0.2f)
            {
                HarryDamageTimer = 0f;
                h.TakeDamage(BulbDamageToHarry, null, Vector.Zero, Vector.Zero, Name.None);
            }
        }

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            HarryDamageTimer += DeltaTime;
        }

        public partial class stateIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Tentacula)a;
                switch (pc)
                {
                    case 0:
                        self.PlaySoundAngry();
                        self.LoopAnim("idlemad");
                        self.Sleep(0.01f);
                        return 1;
                    case 1:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateStun
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Tentacula)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.LoopAnim("Idle");
                        self.Sleep(2.0f);
                        return 1;
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.GotoState("stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class statePatrol
        {
            public override string[] Labels => _begin;
            /// <summary>Beyond AttachRaduis: the limbs come off, 0.1 s, again. Within: the limbs on; within TooClose ×
            /// Scale: stop and turn the closest limb to Harry, idle; within SightRadius: walk 2 × GroundSpeed towards him
            /// if it may move, sees him and has limbs; else idle.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Tentacula)a;
                switch (pc)
                {
                    case 0:
                        self.vTargetDir = self.PlayerHarry.Location - self.Location;
                        if (VSize(self.vTargetDir) > self.AttachRaduis)
                        {
                            if (self.bHasGoodLimbs) self.DeAttachAllLimbs();
                            self.Sleep(0.1f);
                            return 1;
                        }
                        goto case 2;
                    case 1:
                        self.GotoState("statePatrol");
                        return Stop;
                    case 2:
                        if (VSize(self.vTargetDir) <= self.AttachRaduis && !self.bHasGoodLimbs) self.AttachAllLimbs();
                        if (VSize(self.vTargetDir) <= self.TooClose * self.Scale)
                        {
                            self.rNewRot = self.vTargetDir.Rotation();
                            self.Acceleration = Vector.Zero;
                            self.Velocity = Vector.Zero;
                            self.firstLimb = self.ClosestLimb();
                            if (self.firstLimb >= 0)
                                self.DesiredRotation.Yaw = (int)(self.rNewRot.Yaw - self.limbs[self.firstLimb].relYaw);
                            self.GotoState("stateIdle");
                        }
                        else if (VSize(self.vTargetDir) < self.SightRadius)
                        {
                            if (self.bCouldMove && self.LineOfSightTo(self.PlayerHarry) && self.HasLimbs())
                            {
                                self.vNewLoc = self.Location + 2f * self.GroundSpeed * self.vTargetDir / VSize(self.vTargetDir);
                                self.GotoState("stateGotoHarry");
                            }
                            else self.GotoState("stateIdle");
                        }
                        else self.GotoState("stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateGotoHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Tentacula)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Walk");
                        self.bRotateToDesired = false;
                        self.MoveTo(self.vNewLoc);
                        return 1;
                    case 1:
                        self.bRotateToDesired = true;
                        self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.TentaculaLimb.</summary>
    public partial class TentaculaLimb
    {
        static readonly string[] _begin = { "Begin" };

        /// <summary>Harry touching the limb's head box loses DamageToHarry (at most every 0.2 s); a limb still up goes back
        /// to idle.</summary>
        public override void ColObjTouch(Actor Other, GenericColObj ColObj)
        {
            if (!(Other is harry h)) return;
            if (HarryDamageTimer > 0.2f)
            {
                HarryDamageTimer = 0f;
                h.TakeDamage(DamageToHarry, this, ColObj.Location, Vector.Zero, Name.None);
            }
            var s = GetStateName();
            if (s != "stateTwitch" && s != "stateDie" && s != "stateStun" && s != "stateStunned" && s != "stateBackToIdle")
                GotoState("stateBackToIdle");
        }

        public virtual void PlaySoundOuch()
        {
            switch (Rand(3))
            {
                case 0: PlaySound(new ObjRef("HPSounds.Critters_sfx.VT_big_ouch1")); break;
                case 1: PlaySound(new ObjRef("HPSounds.Critters_sfx.VT_big_ouch2")); break;
                case 2: PlaySound(new ObjRef("HPSounds.Critters_sfx.VT_big_ouch3")); break;
            }
        }

        public virtual void PlaySoundWilt()
        {
            if (Rand(8) == 0) PlaySound(new ObjRef("HPSounds.Critters_sfx.VT_big_wilt"));
        }

        public virtual void PlaySoundAttack()
        {
            switch (Rand(3))
            {
                case 0: PlaySound(new ObjRef("HPSounds.Critters_sfx.VT_big_attack1")); break;
                case 1: PlaySound(new ObjRef("HPSounds.Critters_sfx.VT_big_attack2")); break;
                case 2: PlaySound(new ObjRef("HPSounds.Critters_sfx.VT_big_attack3")); break;
            }
        }

        /// <summary>No Super.Tick (as the original). A cut limb lets its head box go after a second.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            HarryDamageTimer += DeltaTime;
            if (bGood)
            {
                TestTime = 0f;
                return;
            }
            TestTime += DeltaTime;
            if (TestTime > 1f && headBox.Owner != null)
            {
                headBox.AnimBone = 0;
                headBox.SetOwner(null);
            }
        }

        public partial class stateIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (TentaculaLimb)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Idle");
                        self.idleTime = self.RandRange(self.MinIdleTime, self.MaxIdleTime);
                        if (self.idleTime <= 0f) self.idleTime = 0.01f;
                        self.Sleep(self.idleTime);
                        return 1;
                    case 1:
                        self.AnimRate = 0f;
                        self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateBackToIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (TentaculaLimb)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("Idle", 1f, 0.5f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.GotoState("stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class statePatrol
        {
            public override string[] Labels => _begin;
            /// <summary>Only the bulb's AttackLimb attacks: Harry within TooClose → the Attack anim; then idle.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (TentaculaLimb)a;
                switch (pc)
                {
                    case 0:
                        if (self.Owner != null && (self.Owner as Tentacula)?.AttackLimb != self)
                        {
                            self.GotoState("stateIdle");
                            return Stop;
                        }
                        self.vTargetDir = self.PlayerHarry.Location - self.Location;
                        if (VSize(self.vTargetDir) <= self.TooClose)
                        {
                            self.PlaySoundAttack();
                            self.PlayAnim("Attack");
                            self.FinishAnim();
                            return 1;
                        }
                        goto case 1;
                    case 1:
                        self.GotoState("stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateStun
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (TentaculaLimb)a;
                switch (pc)
                {
                    case 0:
                        self.PlaySoundOuch();
                        self.PlayAnim("stun");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.GotoState("stateStunned");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateStunned
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (TentaculaLimb)a;
                switch (pc)
                {
                    case 0:
                        self.PlaySoundWilt();
                        self.LoopAnim("Stunned");
                        self.stunnedTime = self.RandRange(self.MinStunnedTime, self.MaxStunnedTime);
                        if (self.stunnedTime <= 0f) self.stunnedTime = 0.01f;
                        self.Sleep(self.stunnedTime);
                        return 1;
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.GotoState("stateWake");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateWake
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (TentaculaLimb)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("wake");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.GotoState("stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateDie
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (TentaculaLimb)a;
                switch (pc)
                {
                    case 0:
                        self.PlaySoundOuch();
                        self.PlayAnim("Die");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.GotoState("stateTwitch");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateTwitch
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (TentaculaLimb)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("twitch");
                        self.Sleep(10.0f);
                        return 1;
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.GotoState("stateTwitch");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.TentaculaSpell.</summary>
    public partial class TentaculaSpell
    {
        static readonly string[] _begin = { "Begin" };

        public partial class stateIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Stop;

            /// <summary>Diffindo on a limb's spell box: ignored while the limb is stunned/waking (and spell-proof once it
            /// is dead); else the limb dies upright (its yaw only), lets go of its bone and its head box collides fully;
            /// the box lets go too and is destroyed.</summary>
            public override bool HandleSpellDiffindo(HPawn a, baseSpell spell, Vector vHitLocation)
            {
                var self = (TentaculaSpell)a;
                var s = self.Owner.GetStateName();
                if (s == "stateStun" || s == "stateStunned" || s == "stateWake") return false;
                if (s == "stateDie" || s == "stateTwitch")
                {
                    self.eVulnerableToSpell = ESpellType.SPELL_None;
                    return false;
                }
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                self.Owner.SetRotation(new Rotator(0, self.Owner.Rotation.Yaw, 0));
                self.Owner.GotoState("stateDie");
                var limb = (TentaculaLimb)self.Owner;
                limb.bGood = false;
                limb.headBox?.SetCollision(true, true, true);
                limb.AnimBone = 0;
                limb.SetOwner(null);
                self.AnimBone = 0;
                self.SetOwner(null);
                self.Destroy();
                return true;
            }
        }
    }

    public partial class HPawn
    {
        /// <summary>hgame.HPawn.ColObjTouch: empty (a GenericColObj's touch; owners override it).</summary>
        public virtual void ColObjTouch(Actor Other, GenericColObj ColObj) { }
    }

    /// <summary>Hand port of hgame.GenericColObj.</summary>
    public partial class GenericColObj
    {
        public override bool Global_HandleSpellFlipendo(baseSpell spell, Vector vHitLocation) =>
            ((HPawn)Owner).HandleSpellFlipendo(spell, vHitLocation);

        public override void Global_Touch(Actor Other)
        {
            if (Owner is HPawn p) p.ColObjTouch(Other, this);
        }
    }
}
