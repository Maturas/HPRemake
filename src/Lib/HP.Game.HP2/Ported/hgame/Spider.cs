using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.7: Ch3Diffindo's spiders — hgame.Spider (the shared walk: forward, to the group's SpiderMarker, wander around it, get
// lost and come back), hgame.SpiderSmall (attacks a Harry who stands still, climbs onto him, drops off when he moves; a
// moving Harry squishes it) and hgame.SpiderMarker (the group centre; spawning from SpiderSpawners is not reached in
// Ch3Diffindo, whose markers spawn nothing). Debug ClientMessage/Log lines are left out. The spiders' paths draw the
// random stream (GroundSpeed, MoveTo points, the bite bone), so goldens compare their states, not positions.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.Spider.</summary>
    public partial class Spider
    {
        static Spider _default;
        static Spider Def => _default ??= new Spider();

        /// <summary>hgame.Spider.PreBeginPlay: jumpers start without physics or world collision, the others walk; a random
        /// size; attendants do not block.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (bJumper)
            {
                SetPhysics(EPhysics.PHYS_None);
                bCollideWorld = false;
            }
            else SetPhysics(EPhysics.PHYS_Walking);
            if (bRandomSize) DrawScale *= RandRange(0.7f, 1.5f);
            if (IsA("SpiderAttendent")) SetCollision(true, false, bBlockPlayers);
        }

        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            UpdateFriendsList();
        }

        public override void PlayerCutCapture()
        {
            SavedState = GetStateName();
            if (SavedState != "OutForTheCount") GotoState("CutIdle");
        }

        public override void PlayerCutRelease()
        {
            if (SavedState != "OutForTheCount") GotoState(SavedState);
        }

        /// <summary>hgame.Spider.UpdateFriendsList: a large spider notes the other large spiders of its group.</summary>
        public virtual void UpdateFriendsList()
        {
            if (!(this is SpiderLarge)) return;
            foreach (var t in AllActors<SpiderLarge>())
                if (t != this && t.GroupName == GroupName && numFriends < myFriends.Length) myFriends[numFriends++] = t;
        }

        public virtual void playSquishSound()
        {
            squishSound = new ObjRef(Rand(2) == 1 ? "HPSounds.Critters_sfx.spider_small_squish2" : "HPSounds.Critters_sfx.spider_small_squish");
            float vol = RandRange(0.6f, 1.0f), pitch = RandRange(0.8f, 1.2f);
            PlaySound(squishSound, SoundSlot.None, vol, false, 10000f, pitch);
        }

        public virtual void playAttackSound()
        {
            int r = Rand(3);
            var s = new ObjRef(r == 0 ? "HPSounds.Critters_sfx.firecrab_ouch_A" : r == 1 ? "HPSounds.Critters_sfx.firecrab_ouch_B" : "HPSounds.Critters_sfx.firecrab_ouch_C");
            float vol = RandRange(0.6f, 1.0f), pitch = RandRange(0.8f, 1.2f);
            PlaySound(s, SoundSlot.None, vol, false, 10000f, pitch);
        }

        /// <summary>hgame.Spider.AttackHarryCheck: a small spider attacks a standing Harry (speed under 5) within its
        /// SightRadius; a large one any Harry within it.</summary>
        public virtual bool AttackHarryCheck()
        {
            if (PlayerHarry == null) return false;
            var vTargetDir = PlayerHarry.Location - Location;
            if (this is SpiderSmall) return VSize(PlayerHarry.Velocity) < 5f && VSize(vTargetDir) < SightRadius;
            if (this is SpiderLarge) return VSize(vTargetDir) < SightRadius;
            return false;
        }

        /// <summary>hgame.Spider.Touch: a moving Harry squishes a small spider that is not attacking.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (this is SpiderSmall && !IsInState("Attack") && Other is harry)
            {
                if (VSize(PlayerHarry.Velocity) != 0f)
                {
                    playSquishSound();
                    GotoState("DeadSpider");
                }
            }
            else base.Global_Touch(Other);
        }

        /// <summary>hgame.Spider.InitSpider: the group's centre marker, a random ground speed, the forward walk, the
        /// collision scaled with DrawScale.</summary>
        public virtual void InitSpider()
        {
            foreach (var m in AllActors<SpiderMarker>())
                if (m.bCenter && m.GroupName == GroupName) { currentMarker = m; break; }
            GroundSpeed = NormalSpeed + FRand() * 10f;
            forward = forwardDistance;
            numSpells = numSpellsDefault;
            if (DrawScale != Def.DrawScale) ScaleCollision();
        }

        void ScaleCollision() => SetCollisionSize(DefaultOf().CollisionRadius * DrawScale / DefaultOf().DrawScale, DefaultOf().CollisionHeight * DrawScale / DefaultOf().DrawScale);

        /// <summary>The class default object of this spider's class (Default.CollisionRadius etc.).</summary>
        Spider DefaultOf() => this is SpiderSmall ? SpiderSmall.Def : this is SpiderLarge ? SpiderLarge.Def : Def;

        /// <summary>hgame.Spider.getNewDirection: the marker's edge towards it, offset sideways up to 200 uu either way.</summary>
        public virtual Vector getNewDirection()
        {
            // no marker: Accessed None reads (0,0,0) / 0 in the original
            var mLoc = currentMarker != null ? currentMarker.Location : Vector.Zero;
            var vToMarker = Normal(mLoc - Location);
            var vToMarkerEdge = vToMarker * (currentMarker != null ? currentMarker.CollisionRadius : 0f);
            var vRight = Vector.Cross(vToMarker, new Vector(0f, 0f, 1f));
            if (Rand(2) == 0) return mLoc + vToMarkerEdge + vRight * (FRand() * 200f);
            return mLoc + vToMarkerEdge + (-vRight) * (FRand() * 200f);
        }

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (bDespawned) GotoState("FellInAHole");
        }

        static readonly string[] _begin = { "Begin" };

        public partial class CutIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Spider)a;
                if (self.SavedState != "OutForTheCount") self.LoopAnim("Idle");
                self.Acceleration = Vector.Zero;
                self.Velocity = Vector.Zero;
                return Stop;
            }
        }

        public partial class BeginSpider
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Spider)a;
                if (self.IsA("SpiderAttendent")) { self.GotoState("preAttackSetup"); return Stop; }
                if (self.IsA("SpiderDead")) { self.GotoState("StartPatrolling"); return Stop; }
                self.InitSpider();
                self.LoopAnim("Idle");
                self.GotoState(self.waitForTrigger ? "waitingForTrigger" : "checkForwardDistance");
                return Stop;
            }
        }

        public partial class checkForwardDistance
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Spider)a;
                self.GotoState(self.forward != 0f ? "WalkForward" : "moveToMarker");
                return Stop;
            }
        }

        public partial class moveToMarker
        {
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Spider)a;
                self.Global_Tick(DeltaTime);
                if (self.AttackHarryCheck() && self.forward == 0f && !self.IsInState("CutIdle")) self.GotoState("preAttackCheck");
                if (self.Velocity == Vector.Zero)
                {
                    self.LoopAnim("Idle");
                    self.GotoState("Wander");
                }
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (Spider)a;
                self.Global_HitWall(HitNormal, Wall);
                if (Wall != self.PlayerHarry)
                {
                    self.Acceleration *= HitNormal * 10f;
                    self.DesiredRotation = HitNormal.Rotation();
                    self.SetRotation(HitNormal.Rotation());
                    self.GotoState("Wander");
                }
            }

            public override void UnTouch(Actor a, Actor Other)
            {
                var self = (Spider)a;
                self.Global_UnTouch(Other);
                if (Other is SpiderMarker m && m == self.currentMarker)
                {
                    self.Velocity = Vector.Zero;
                    self.Acceleration = Vector.Zero;
                    self.GotoState("AtMarker");
                }
            }

            public override string[] Labels => _begin;
            /// <summary>Begin: walk; the destination is the spider's location plus the marker offset scaled
            /// component-wise by its sideways cross product times a random 0–205 (as the script writes it).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Spider)a;
                if (pc != 0) return Stop;
                self.LoopAnim("Walk");
                // A spider without a marker (a group with no centre SpiderMarker, Adv7SlythComRoom): currentMarker.Location
                // is an Accessed None in the original, which reads (0,0,0) and goes on.
                self.vDirectionVector = (self.currentMarker != null ? self.currentMarker.Location : Vector.Zero) - self.Location;
                var side = Vector.Cross(self.vDirectionVector, new Vector(0f, 0f, 1f));
                if (self.Rand(2) == 0) self.vDir = self.Location + self.vDirectionVector * (side * (self.FRand() * 205f));
                else self.vDir = self.Location - self.vDirectionVector * (side * (self.FRand() * 205f));
                self.MoveTo(self.vDir);
                return 1;
            }
        }

        public partial class WalkForward
        {
            public override void BeginState(Actor a) => a.LoopAnim("Walk");

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Spider)a;
                self.Global_Tick(DeltaTime);
                self.forward -= VSize(self.Velocity) * DeltaTime;
                if (self.forward <= 0f)
                {
                    self.forward = 0f;
                    self.GotoState("moveToMarker");
                }
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Spider)a;
                if (pc != 0) return Stop;
                self.MoveTo(self.Location + self.Rotation.Vector() * self.forwardDistance);
                return 1;
            }
        }

        public partial class AtMarker
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Spider)a;
                self.GotoState(self.canWander ? "Wander" : "Wait");
                return Stop;
            }
        }

        public partial class Wander
        {
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Spider)a;
                self.Global_Tick(DeltaTime);
                if (self.AttackHarryCheck() && !self.IsInState("CutIdle")) self.GotoState("preAttackCheck");
                else if (VSize(self.Velocity) < self.GroundSpeed / 3.0f)
                {
                    self.SetLocation(self.OldLocation);
                    self.GotoState("ImLost");
                }
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (Spider)a;
                self.Global_HitWall(HitNormal, Wall);
                if (Wall != self.PlayerHarry)
                {
                    self.SetLocation(self.OldLocation);
                    self.GotoState("Wander");
                }
            }

            public override void Touch(Actor a, Actor Other)
            {
                var self = (Spider)a;
                self.Global_Touch(Other);
                if (!(Other is SpiderSmall) && !(Other is SpiderLarge)) self.GotoState("Wander");
            }

            public override void Bump(Actor a, Actor Other) => Touch(a, Other);

            public override void UnTouch(Actor a, Actor Other)
            {
                var self = (Spider)a;
                self.Global_UnTouch(Other);
                if (Other is SpiderMarker m && m == self.currentMarker)
                {
                    self.Velocity = Vector.Zero;
                    self.Acceleration = Vector.Zero;
                    self.GotoState("RandomWait");
                }
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Spider)a;
                switch (pc)
                {
                    case 0:
                        self.GroundSpeed = self.NormalSpeed;
                        self.ScaleCollision();
                        if (self.atTheEdge) { self.GotoState("walkAway"); return Stop; }
                        if (!self.AttackHarryCheck())
                        {
                            self.vDir = self.getNewDirection();
                            self.MoveTo(self.vDir);
                            return 1;
                        }
                        goto case 1;
                    case 1:
                        self.LoopAnim("Walk", 0.85f);
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class walkAway
        {
            public override void BeginState(Actor a) => ((Spider)a).EdgeCounter = a.FRand() * 1.5f + 1.5f;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Spider)a;
                self.Global_Tick(DeltaTime);
                self.EdgeCounter -= DeltaTime;
                if (self.EdgeCounter <= 0f)
                {
                    self.Acceleration = Vector.Zero;
                    self.Velocity = Vector.Zero;
                    self.GotoState("Wander");
                }
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Spider)a;
                if (pc != 0) return Stop;
                self.atTheEdge = false;
                self.LoopAnim("Walk", 0.85f);
                self.MoveToward(self.currentMarker);
                return 1;
            }
        }

        public partial class Wait
        {
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Spider)a;
                self.Global_Tick(DeltaTime);
                if (self.AttackHarryCheck() && !self.IsInState("CutIdle")) self.GotoState("preAttackCheck");
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                a.LoopAnim("Idle");
                a.Velocity = Vector.Zero;
                a.Acceleration = Vector.Zero;
                return Stop;
            }
        }

        public partial class jumpOffWall
        {
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Spider)a;
                self.Global_Tick(DeltaTime);
                if (self.jumpDistance > 0f)
                {
                    self.SetLocation(self.Location + self.vDirectionVector * (200f * DeltaTime));
                    self.jumpDistance -= 200f * DeltaTime;
                }
                else self.GotoState("StartLandingFromJump");
            }

            public override Vector findWallNormal(Spider self)
            {
                GetAxes(self.Rotation, out _, out _, out var Z);
                return Z;
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Spider)a;
                self.vDirectionVector = self.findWallNormal();
                self.PlayAnim("walk2jump");
                return Stop;
            }
        }

        public partial class StartLandingFromJump
        {
            public override void Landed(Actor a, Vector HitNormal) => a.GotoState("LandFromJump");

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Spider)a;
                self.SetPhysics(EPhysics.PHYS_Walking);
                self.bCollideWorld = true;
                self.rRotationVector = (self.PlayerHarry.Location - self.Location).Rotation();
                self.rRotationVector.Pitch = 0;
                self.DesiredRotation = self.rRotationVector;
                return Stop;
            }
        }

        public partial class LandFromJump
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.PlayAnim("Landed");
                        a.FinishAnim();
                        return 1;
                    case 1:
                        a.GotoState("checkForwardDistance");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class waitingForTrigger
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) =>
                a.GotoState(((Spider)a).bJumper ? "jumpOffWall" : "checkForwardDistance");

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                a.LoopAnim("Idle");
                return Stop;
            }
        }

        public partial class RandomWait
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.LoopAnim("Idle");
                        ((Pawn)a).Sleep(a.FRand() * 2f);
                        return 1;
                    case 1:
                        a.GotoState("Wander");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class ImLost
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Spider)a;
                switch (pc)
                {
                    case 0:
                        self.MoveToward(self.PlayerHarry);
                        return 1;
                    case 1:
                        self.Sleep(1.5f);
                        return 2;
                    case 2:
                        self.GotoState("Wander");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class FellInAHole
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                a.Destroy();
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.SpiderSmall.</summary>
    public partial class SpiderSmall
    {
        static SpiderSmall _def;
        internal static SpiderSmall Def => _def ??= new SpiderSmall();

        public override void Global_Timer() => Destroy();

        public virtual bool harryIsStill() => VSize(PlayerHarry.Velocity) < 5f;

        static readonly string[] _begin = { "Begin" };

        public partial class preAttackCheck
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { a.GotoState("Attack"); return Stop; }
        }

        public partial class Attack
        {
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (SpiderSmall)a;
                if (Wall == self.PlayerHarry) return;
                if (self.Floor == new Vector(0f, 0f, 1f)) self.Acceleration *= (-HitNormal) * 10f;
                else self.Acceleration *= HitNormal * 10f;
                self.GotoState("Wander");
            }

            public override void Bump(Actor a, Actor Other) => Touch(a, Other);

            public override void Touch(Actor a, Actor Other)
            {
                var self = (SpiderSmall)a;
                self.Global_Touch(Other);
                if (!(Other is harry)) return;
                if (VSize(self.PlayerHarry.Velocity) < 5f)
                {
                    self.Velocity = Vector.Zero;
                    self.Acceleration = Vector.Zero;
                }
                else
                {
                    self.playSquishSound();
                    self.GotoState("DeadSpider");
                }
            }

            public override void UnTouch(Actor a, Actor Other)
            {
                var self = (SpiderSmall)a;
                self.Global_UnTouch(Other);
                if (Other.IsA("SpiderStickyWeb")) self.GroundSpeed = self.NormalSpeed;
            }

            public override string[] Labels => _begin;
            /// <summary>Begin: face and walk to Harry; while he stands still and is more than 30 uu away (2D), every 0.2 s
            /// face and walk again (pitch levelled); then stop: a moving Harry is chased, a still one climbed.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderSmall)a;
                switch (pc)
                {
                    case 0:
                        self.FaceHarry(false);
                        self.MoveToward(self.PlayerHarry);
                        return 1;
                    case 1:
                        if (self.harryIsStill() && VSize2D(self.PlayerHarry.Location - self.Location) > 30f)
                        {
                            self.Sleep(0.2f);
                            return 2;
                        }
                        goto case 3;
                    case 2:
                        self.FaceHarry(false);
                        self.MoveToward(self.PlayerHarry);
                        return 4;
                    case 4:
                        self.currentRotation = self.Rotation;
                        self.currentRotation.Pitch = 0;
                        self.SetRotation(self.currentRotation);
                        goto case 1;
                    case 3:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.GotoState(self.harryIsStill() ? "AttachToHarry" : "ChaseHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>vDir towards Harry and SetRotation(rotator(vDir)); optionally with the pitch levelled after.</summary>
        void FaceHarry(bool level)
        {
            vDir = Normal(PlayerHarry.Location - Location);
            SetRotation(vDir.Rotation());
            if (!level) return;
            currentRotation = Rotation;
            currentRotation.Pitch = 0;
            SetRotation(currentRotation);
        }

        public partial class ChaseHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderSmall)a;
                switch (pc)
                {
                    case 0:
                        self.FaceHarry(true);
                        self.MoveToward(self.PlayerHarry);
                        return 1;
                    case 1:
                        self.Sleep(0.2f);
                        return 2;
                    case 2:
                        self.GotoState("Wander");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class AttachToHarry
        {
            public override void BeginState(Actor a) => ((SpiderSmall)a).iteratorCheck = 10;
            public override void EndState(Actor a) { }

            /// <summary>Every 11th tick: a moving Harry shakes the spider off (falling, back to the marker), else a bite
            /// sound.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpiderSmall)a;
                self.Global_Tick(DeltaTime);
                self.iteratorCheck--;
                if (self.iteratorCheck >= 0) return;
                self.iteratorCheck = 10;
                if (!self.harryIsStill())
                {
                    self.StopSound(self.squishSound, SoundSlot.None);
                    self.Detach(self.PlayerHarry);
                    self.SetOwner(null);
                    self.SetPhysics(EPhysics.PHYS_Falling);
                    self.PrePivot = Vector.Zero;
                    self.GotoState("moveToMarker");
                }
                else
                {
                    float vol = self.RandRange(0.6f, 1.0f), pitch = self.RandRange(0.8f, 1.2f);
                    self.PlaySound(self.spiderBiteSound, SoundSlot.None, vol, false, 200f, pitch);
                }
            }

            public override string[] Labels => _begin;
            /// <summary>Begin: a random cloak bone and offset, walk under it, then ride on Harry (AttachToOwner: PHYS_Trailer
            /// following the owner; the bone placement is presentation here), facing away from him.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderSmall)a;
                switch (pc)
                {
                    case 0:
                        self.randNum = self.Rand(3);
                        switch (self.randNum)
                        {
                            case 1:
                                self.BoneName = "Cloak02 Ponytail2";
                                self.pivotAmount = new Vector(self.FRand() * 16f, 2f, 19f);
                                break;
                            case 2:
                                self.BoneName = "Cloak02 Ponytail2";
                                self.pivotAmount = new Vector(self.FRand() * 16f, -2f, 19f);
                                break;
                            default:
                                self.BoneName = "Cloak01 Tail1";
                                float x = self.FRand() * 12f, y = self.FRand() * 2f;
                                self.pivotAmount = new Vector(x, y, 17f);
                                break;
                        }
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.BonePosition = self.PlayerHarry.BonePos(self.BoneName);
                        self.BonePosition.Z = self.Location.Z;
                        self.MoveTo(self.BonePosition);
                        return 1;
                    case 1:
                        self.Sleep(0.05f);
                        return 2;
                    case 2:
                        self.vDir = self.PlayerHarry.Rotation.Vector();
                        self.Rot = self.vDir.Rotation();
                        self.Rot.Yaw += 32768;
                        self.SetRotation(self.Rot);
                        self.SetOwner(self.PlayerHarry);
                        self.AttachToOwner(self.BoneName);
                        self.PrePivot = self.pivotAmount;
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class DeadSpider
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderSmall)a;
                self.Velocity = Vector.Zero;
                self.Acceleration = Vector.Zero;
                self.currentRotation = self.Rotation;
                self.currentRotation.Pitch = 0;
                self.SetRotation(self.currentRotation);
                self.LoopAnim("Idle");
                self.SetTimer(self.leaveDeadSpider, false);
                return Stop;
            }
        }
    }

    public partial class SpiderLarge
    {
        static SpiderLarge _def;
        internal static SpiderLarge Def => _def ??= new SpiderLarge();
    }

    /// <summary>Hand port of hgame.SpiderMarker (a spider group's centre; the respawn check).</summary>
    public partial class SpiderMarker
    {
        /// <summary>hgame.SpiderMarker.PreBeginPlay: SetCollision() (a no-op: omitted flags keep their values), no world
        /// collision, the first PlayerPawn, the first Aragog.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollision(bCollideActors, bBlockActors, bBlockPlayers);
            bCollideWorld = false;
            foreach (var p in AllActors<PlayerPawn>()) { PlayerHarry = p; break; }
            foreach (var s in AllActors<Aragog>()) { Spider = s; break; }
        }

        /// <summary>hgame.SpiderMarker.PostBeginPlay (no Super): touchable, not blocking; spawners for a respawning group.</summary>
        public override void Global_PostBeginPlay()
        {
            SetCollision(true, false, false);
            if (numSmallSpiders != 0 || numLargeSpiders != 0)
            {
                FindClosestSpawner();
                checkTime = checkSpiderTime;
            }
        }

        /// <summary>hgame.SpiderMarker.FindClosestSpawner: the nearest small / large SpiderSpawner.</summary>
        public virtual void FindClosestSpawner()
        {
            float best = 1.2157522E+09f;
            if (numSmallSpiders != 0)
                foreach (var ss in AllActors<SpiderSpawner>())
                    if (ss.bSmallSpiders && VSize(ss.Location - Location) < best) { smallSpawner = ss; best = VSize(ss.Location - Location); }
            best = 1.2157522E+09f;
            if (numLargeSpiders != 0)
                foreach (var ss in AllActors<SpiderSpawner>())
                    if (!ss.bSmallSpiders && VSize(ss.Location - Location) < best) { largeSpawner = ss; best = VSize(ss.Location - Location); }
        }

        public virtual void incrementNumSmallSpiders() { if (numSmallSpiders != 0) numSmallSpiders++; }
        public virtual void incrementNumLargeSpiders() { if (numLargeSpiders != 0) numLargeSpiders++; }

        public virtual void disableMarker()
        {
            numLargeSpiders = 0;
            numSmallSpiders = 0;
            GotoState("disabled");
        }

        public override void Global_Touch(Actor Other) => base.Global_Touch(Other);
        public override void Global_UnTouch(Actor Other) => base.Global_UnTouch(Other);
        public override void Global_Bump(Actor Other) => Touch(Other);

        public partial class justWait
        {
            /// <summary>Every checkSpiderTime seconds: respawn the group's missing spiders from the spawners.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpiderMarker)a;
                if (self.numSmallSpiders == 0 && self.numLargeSpiders == 0) return;
                self.checkTime -= DeltaTime;
                if (self.checkTime > 0f) return;
                self.checkTime = self.checkSpiderTime;
                int smallFound = 0, largeFound = 0;
                if (self.numSmallSpiders != 0)
                    foreach (var s in self.AllActors<SpiderSmall>()) if (s.GroupName == self.GroupName) smallFound++;
                if (self.numLargeSpiders != 0)
                    foreach (var s in self.AllActors<SpiderLarge>()) if (s.GroupName == self.GroupName) largeFound++;
                if (largeFound < self.numLargeSpiders) self.largeSpawner.SpawnRandomSpiders(self.numLargeSpiders - largeFound);
                if (smallFound < self.numSmallSpiders) self.smallSpawner.SpawnRandomSpiders(self.numSmallSpiders - smallFound);
            }
        }
    }
}
