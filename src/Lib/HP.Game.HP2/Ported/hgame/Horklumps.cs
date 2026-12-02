using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.6: Horklumps (hgame.Horklumps, a mushroom that puffs poison at a Harry close by; Diffindo cuts its head off) with
// HorklumpsHead/Stem/Lump, PoisonCloud(Cut) and ThrownPoisonCloud. Golden: h2_4 hub_gnome (Horklumps6 next to the
// courtyard teleport: PoisonCloud0..3 at 905/1086/1208/1330; Horklumps8/9 clouds 2098/2100 and Health 100 → 94 during the
// gnome approach; H26HorklumpsTests). Debug ClientMessage calls behind `if (false)` are left out.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.Horklumps.</summary>
    public partial class Horklumps
    {
        static readonly ObjRef sndHeadPopOff = new ObjRef("HPSounds.General.horklump_mushroom_head_popoff");

        /// <summary>hgame.Horklumps.PreBeginPlay: HChar's, then the collision scaled by DrawScale.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollisionSize(CollisionRadius * DrawScale, CollisionHeight * DrawScale);
        }

        bool HarryInCutScene => (PlayerHarry?.myHUD as baseHUD)?.bCutSceneMode ?? false;

        /// <summary>state ReadyAndWaiting (auto): idle anims, a cloud at a Harry within triggerCloudDistance (at most every
        /// 2 s), Bump stops Harry dead and puffs, Diffindo cuts the head off.</summary>
        public partial class ReadyAndWaiting
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Horklumps)a;
                self.Global_Tick(DeltaTime);
                self.waitTime += DeltaTime;
            }

            public override void ShootPoison(Horklumps self)
            {
                if (self.waitTime <= 2f) return;
                self.waitTime = 0f;
                self.aCloud = self.Spawn(typeof(PoisonCloud), self, default, self.Location + new Vector(0f, 0f, -10f), self.Rotation) as PoisonCloud;
                // Accessed None in the original when the spawn fails (the assignments are skipped).
                if (self.aCloud == null) return;
                self.aCloud.fLifetime = self.cloudLifetime;
                self.aCloud.iDamage = self.cloudDamage;
                self.aCloud.collideRadius = self.cloudRadius;
                self.aCloud.DamageInterval = self.cloudDamageInterval;
            }

            public override void ShootPoisonCut(Horklumps self)
            {
                if (self.waitTime <= 2f) return;
                self.waitTime = 0f;
                self.aCloud = self.Spawn(typeof(PoisonCloudCut), self, default, self.Location, self.Rotation) as PoisonCloud;
                if (self.aCloud == null) return;
                self.aCloud.fLifetime = self.cloudLifetime;
                self.aCloud.iDamage = self.cloudDamage;
                self.aCloud.collideRadius = self.cloudRadius;
            }

            /// <summary>LoseHead: destroyed, replaced by a stem and a head 35 uu up (same size and scale), a pop-off sound.
            /// The original keeps running after its own Destroy (the spawns are owned by the deleted actor).</summary>
            public override void LoseHead(Horklumps self)
            {
                var replaceLocation = self.Location;
                var replaceRotation = self.Rotation;
                float replaceRadius = self.CollisionRadius, replaceHeight = self.CollisionHeight, replaceScale = self.DrawScale;
                self.Destroy();
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                var replaceStem = self.Spawn(typeof(HorklumpsStem), null, default, self.Location, self.Rotation) as HorklumpsStem;
                var replaceHead = self.Spawn(typeof(HorklumpsHead), null, default, self.Location + new Vector(0f, 0f, 35f), self.Rotation) as HorklumpsHead;
                if (replaceHead != null && replaceStem != null)
                {
                    replaceHead.SetCollisionSize(replaceRadius, replaceHeight);
                    replaceHead.DrawScale = replaceScale;
                    replaceStem.SetCollisionSize(replaceRadius, replaceHeight);
                    replaceStem.DrawScale = replaceScale;
                }
                float v = self.RandRange(0.6f, 1.0f), p = self.RandRange(0.8f, 1.2f);
                self.PlaySound(sndHeadPopOff, SoundSlot.Misc, v, false, 95000f, p);
            }

            public override bool HandleSpellDiffindo(HPawn self, baseSpell spell, Vector vHitLocation)
            {
                var h = (Horklumps)self;
                h.ShootPoisonCut();
                h.LoseHead();
                return true;
            }

            public override void Bump(Actor a, Actor Other)
            {
                var self = (Horklumps)a;
                if (Other != self.PlayerHarry) return;
                Other.Acceleration = Vector.Zero;
                Other.Velocity = Vector.Zero;
                self.ShootPoison();
            }

            public override int Code(Actor a, int pc)
            {
                var self = (Horklumps)a;
                switch (pc)
                {
                    case 0:   // Begin:
                    case 1:   // Loop:
                        self.Sleep(self.Rand(2));
                        return 2;
                    case 2:
                        self.randomIdle = self.Rand(3);
                        switch (self.randomIdle)
                        {
                            case 0: self.LoopAnim(new Name("idle1")); break;
                            case 1: self.LoopAnim(new Name("Idle2")); break;
                            case 2: self.LoopAnim(new Name("idle3")); break;
                        }
                        if (!self.HarryInCutScene && Abs(VSize(self.Location - self.PlayerHarry.Location)) < self.triggerCloudDistance)
                        {
                            self.ShootPoison();
                            self.PlayAnim(new Name("Attack"));
                            self.FinishAnim();
                            return 1;
                        }
                        goto case 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.HorklumpsHead: the cut-off head tumbles, can be picked up and thrown; landing from a
    /// throw bursts it into a ThrownPoisonCloud.</summary>
    public partial class HorklumpsHead
    {
        static readonly ObjRef sndHeadExplode = new ObjRef("HPSounds.General.horklump_mushroom_head_explode");

        /// <summary>hgame.HorklumpsHead.PostBeginPlay (no Super call): a random sideways drift of up to 4 uu per tick.</summary>
        public override void Global_PostBeginPlay()
        {
            tempX = FRand() * 4.0f;
            tempY = FRand() * 4.0f;
            if (Rand(2) == 0) tempX = -tempX;
            if (Rand(2) == 0) tempY = -tempY;
        }

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (IsInState("stateBeingThrown")) bObjectCanBePickedUp = false;
        }

        public override void Global_Landed(Vector HitNormal) => bFalling = false;

        public override void ThrownLanded(Vector HitNormal) => ShootPoison();

        /// <summary>hgame.HorklumpsHead.ShootPoison: destroyed with a burst sound, a ThrownPoisonCloud in its place.</summary>
        public virtual void ShootPoison()
        {
            HeadLocation = Location;
            HeadRotation = Rotation;
            Destroy();
            float v = RandRange(0.6f, 1.0f), p = RandRange(0.8f, 1.2f);
            PlaySound(sndHeadExplode, SoundSlot.Misc, v, false, 95000f, p);
            Spawn(typeof(ThrownPoisonCloud), this, default, HeadLocation, HeadRotation);
        }

        /// <summary>state fallOver (auto): a random tumble direction; drifts while falling; a wall turns it.</summary>
        public partial class fallOver
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (HorklumpsHead)a;
                self.Global_Tick(DeltaTime);
                if (self.bFalling) self.SetLocation(self.Location + new Vector(self.tempX, self.tempY, 0f));
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (HorklumpsHead)a;
                self.SetLocation(self.OldLocation);
                self.vMoveDirRot = ToRotator(HitNormal);
                self.vMoveDirRot.Yaw += (int)(65536.0f * (8.0f / 20.0f) / 2.0f * (self.FRand() * 2.0f - 1.0f));
                self.vMoveDirRot.Pitch = 0;
                self.vMoveDirRot.Roll = 0;
                self.GotoState("TurnToNewDir");
            }

            public override int Code(Actor a, int pc)
            {
                var self = (HorklumpsHead)a;
                self.vMoveDir = new Vector(1f, 1f, 1f);
                self.vMoveDirRot = self.Rotation;
                // Rotator components are ints: int += int, the float operand truncated first.
                self.vMoveDirRot.Yaw += (int)(16384 * (8.0f / 20.0f) / 2.0f * (self.FRand() * 2.0f - 1.0f));
                self.vMoveDirRot.Pitch += (int)(8191 * (8.0f / 20.0f) / 2.0f * (self.FRand() * 2.0f - 1.0f));
                self.vMoveDirRot.Roll += (int)(16384 * (8.0f / 20.0f) / 2.0f * (self.FRand() * 2.0f - 1.0f));
                self.vMoveDir = Rot(self.vMoveDir, self.vMoveDirRot);
                self.fRotVel = 0f;
                self.SetRotation(ToRotator(self.vMoveDir));
                return Stop;
            }
        }

        /// <summary>state TurnToNewDir: idle, 0.5 s, turn toward the tumble direction, back to fallOver.</summary>
        public partial class TurnToNewDir
        {
            static readonly string[] _labels = { "Begin", "Wait" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HorklumpsHead)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim(new Name("Idle"));
                        goto case 1;
                    case 1:
                        self.Sleep(0.5f);
                        return 2;
                    case 2:
                        self.TurnTo(self.Location + self.vMoveDir);
                        return 3;
                    case 3:
                        self.GotoState("fallOver");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.HorklumpsStem: wilts after 2 s.</summary>
    public partial class HorklumpsStem
    {
        public partial class wilt
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.Sleep(2.0f);
                        return 1;
                    case 1:
                        a.PlayAnim(new Name("Die"));
                        a.FinishAnim();
                        return 2;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.HorklumpsLump: a chunk that hurts Harry on touch; touch or wall → a PoisonCloud.</summary>
    public partial class HorklumpsLump
    {
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (!CoopIsPartyHarry(Other)) return;   // Not the original (co-op, O2 round 3b): the party Harry touched (Coop.cs)
            ((Pawn)Other).TakeDamage(1, this, Location, Vector.Zero, Name.None);
            Spawn(typeof(PoisonCloud), this, default, Location, Rotation);
            Destroy();
        }

        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            Spawn(typeof(PoisonCloud), this, default, Location, Rotation);
            Destroy();
        }
    }

    /// <summary>Hand port of hgame.PoisonCloud: a short-lived cloud that hurts the (first) Harry within its radius every
    /// DamageInterval, outside cut scenes.</summary>
    public partial class PoisonCloud
    {
        static readonly ObjRef sndSpellHit = new ObjRef("HPSounds.Magic_sfx.spell_hit");

        /// <summary>hgame.PoisonCloud.PostBeginPlay (no Super call): destroyed after fLifetime.</summary>
        public override void Global_PostBeginPlay() => SetTimer(fLifetime, false);

        public override void Global_Timer() => Destroy();

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            waitTime += DeltaTime;
            if (waitTime > DamageInterval)
            {
                waitTime = 0f;
                bCanBeTouched = true;
            }
            // Not the original (co-op, O2 round 3b): the first party Harry in the cloud (PlayerHarry first; alone: him only).
            foreach (var h in CoopPartyHarrys())
            {
                if (!(VSize(Location - h.Location) <= h.CollisionRadius + CollisionRadius && bCanBeTouched)) continue;
                bCanBeTouched = false;
                if (!((PlayerHarry.myHUD as baseHUD)?.bCutSceneMode ?? false))
                    h.TakeDamage(Int(iDamage), Owner as Pawn, Location, Velocity * 1f, "PoisonCloud");
                break;
            }
        }

        public override void Global_Touch(Actor Other)
        {
            if (Other == PlayerHarry && bCanBeTouched) { }
            else if (Other is HPawn hp && !(Other is PoisonCloud) && !(Other is ThrownPoisonCloud) && !(Other is HorklumpsHead)
                     && !(Other is HorklumpsStem) && bCanBeThrown)
            {
                if (!((PlayerHarry.myHUD as baseHUD)?.bCutSceneMode ?? false))
                    hp.HitByThrownObject(1, hp, Location, Velocity * 1f, "PoisonCloud");
            }
            PlaySound(sndSpellHit, SoundSlot.Interact, 1.0f, false, 2000f, 1.0f);
        }

        public override void Global_Bump(Actor Other) => Touch(Other);

        public virtual void playCloudSound()
        {
            int randNum = Rand(6);
            var cloudSound = new ObjRef("HPSounds.Adv11_COS.ss_COS_venomland_0" + (randNum + 1) + "E");
            float v = RandRange(0.6f, 1.0f), p = RandRange(0.5f, 1.6f);
            PlaySound(cloudSound, SoundSlot.None, v, false, 3000f, p);
        }

        /// <summary>state StartHere (auto): the collision radius from the spawner, a cloud sound.</summary>
        public partial class StartHere
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (PoisonCloud)a;
                self.SetCollisionSize(self.collideRadius, 32f);   // Default.CollisionHeight (PoisonCloud and PoisonCloudCut: 32)
                self.playCloudSound();
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.ThrownPoisonCloud: the burst of a thrown Horklumps head. Not colliding; on spawn it
    /// hits every HPawn within 4 × its radius as a thrown object. Its Harry branch (`Pawn == PlayerHarry` inside
    /// `foreach AllActors(class'HPawn')`) never runs: harry extends PlayerPawn, not HPawn — kept as written.</summary>
    public partial class ThrownPoisonCloud
    {
        static readonly ObjRef sndSpellHit = new ObjRef("HPSounds.Magic_sfx.spell_hit");

        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollision(false, false, false);
        }

        /// <summary>hgame.ThrownPoisonCloud.PostBeginPlay (no Super call).</summary>
        public override void Global_PostBeginPlay()
        {
            SetTimer(fLifetime, false);
            bool cut() => (PlayerHarry.myHUD as baseHUD)?.bCutSceneMode ?? false;
            foreach (var pawn in AllActors<HPawn>())
            {
                if ((Actor)pawn == PlayerHarry && bCanBeTouched)
                {
                    bCanBeTouched = false;
                    if (!cut()) pawn.TakeDamage(1, Owner as Pawn, Location, Velocity * 1f, "PoisonCloud");
                }
                if (bCanBeThrown && !cut())
                {
                    var vTargetDir = Location - pawn.Location;
                    if (VSize(vTargetDir) < CollisionRadius * 4f + pawn.CollisionRadius)
                        pawn.HitByThrownObject(1, pawn, Location, Velocity * 1f, "PoisonCloud");
                }
            }
            PlaySound(sndSpellHit, SoundSlot.Interact, 1.0f, false, 2000f, 1.0f);
        }

        public override void Global_Timer() => Destroy();
    }
}
