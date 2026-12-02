using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hub4
{
    /// <summary>
    /// Hand port of Hub4.SneakFilch (work/hp1/src/Hub4/SneakFilch.uc) (M4.4): Filch with his lantern light, a line on
    /// the way to a station, the lantern look and a Rand(11) line in LookAround, and the caught sequence (freeze and
    /// reveal Harry, a Rand(2) line, scold, KillHarry every second). Co-op: BaseSneakActor (M4.4 §0).
    /// </summary>
    public partial class SneakFilch
    {
        /// <summary>
        /// Hub4.SneakFilch.PostBeginPlay: Super; spawn his FilchLantern light here, owned by him, PHYS_Trailer on the
        /// 'lantern' bone (AttachToOwner, KW native: the light follows its owner through PHYS_Trailer).
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LightPointer = Spawn(typeof(FilchLantern), this, Name.None, Location);
            if (LightPointer != null)
            {
                LightPointer.SetOwner(this);
                LightPointer.SetPhysics(EPhysics.PHYS_Trailer);
            }
        }

        /// <summary>Plays a found dialog line on SLOT_Talk (volume 3.2, radius 2000) and keeps its duration + 0.5.</summary>
        void SayFound(string id)
        {
            ObjRef s = ObjRef.None;
            string t = "";
            bSoundResult = FindDialog(id, ref s, ref t);
            DlgSound = s;
            DlgText = t;
            if (bSoundResult && !DlgSound.IsNone)
            {
                duration = GetSoundDuration(DlgSound);
                duration += 0.5f;
                PlaySound(DlgSound, Hp1Slot.Talk, 3.2f, false, 2000.0f, 1.0f);
            }
        }

        static readonly string[] RunLines = { "142FilchD1", "142FilchD2", "142FilchD3", "142FilchD4" };
        static readonly string[] LookLines =
        {
            "142FilchB3", "142FilchB4", "142FilchB5", "142FilchB6", "142FilchB7", "142FilchB8",
            "142FilchC1", "142FilchC2", "142FilchC3", "142FilchC4", "142FilchC5",
        };

        /// <summary>Hub4.SneakFilch.RunToPredeterminedPointStartHack: one of his four D lines (Rand(4)) on the way.</summary>
        public override void RunToPredeterminedPointStartHack() => SayFound(RunLines[Rand(4)]);

        /// <summary>Hub4.SneakFilch.PostPawnAtPatrolPoint: BaseSneakActor's.</summary>
        public override void PostPawnAtPatrolPoint(PatrolPoint CurrentP, PatrolPoint NextP) => base.PostPawnAtPatrolPoint(CurrentP, NextP);

        /// <summary>state Hub4.SneakFilch.LookAround: the lantern look and a line.</summary>
        public new partial class LookAround
        {
            /// <summary>Hub4.SneakFilch.LookAround.Bump: a player Harry → Caught.</summary>
            public override void Bump(Actor a, Actor Other) => ((BaseSneakActor)a).BumpCatch(Other);

            /// <summary>
            /// Hub4.SneakFilch.LookAround.Tick: Super.Tick (BaseSneakActor.LookAround's, which already checks), then
            /// DormantCheckTick and FindHarryTick again (twice per tick, as written).
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SneakFilch)a;
                base.Tick(a, DeltaTime);
                self.DormantCheckTick();
                self.FindHarryTick(DeltaTime);
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.SneakFilch.LookAround code: walk; at the station face its rotation; lantern creak; hold the lantern up;
            /// talk with a Rand(11) B/C line; 3 s; back to patrol or to the station run.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SneakFilch)a;
                switch (pc)
                {
                    case 0:
                        self.GroundSpeed = self.OldGroundspeed;
                        if (self.CurrentRunToLocation == LocationOf(self.LastBaseStation))
                            self.DesiredRotation = self.LastBaseStation != null ? self.LastBaseStation.Rotation : Rotator.Zero;
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.PlaySound("HPSounds.Hub4_sfx.lantern_creak");
                        self.PlayAnim("trans2holdlanternup");
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.PlayAnim("holdlanternup");
                        self.FinishAnim();
                        return 3;
                    case 3:
                        self.PlayAnim("transfromholdlantern");
                        self.FinishAnim();
                        return 4;
                    case 4:
                        self.PlayAnim("trans2talk");
                        self.FinishAnim();
                        return 5;
                    case 5:
                        self.LoopAnim("talk");
                        self.SayFound(LookLines[self.Rand(11)]);
                        self.Sleep(3.0f);
                        return 6;
                    case 6:
                        self.FinishAnim();
                        return 7;
                    case 7:
                        self.PlayAnim("tranfromtalk");
                        self.FinishAnim();
                        return 8;
                    case 8:
                        if (self.bFollowPatrolPoints) self.GotoState("patrol");
                        else self.RunToPredeterminedPoint(self.LastBaseStation);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.SneakFilch.Caught: the caught sequence (M4.4 §0.3: for the whole party).</summary>
        public new partial class Caught
        {
            /// <summary>
            /// Hub4.SneakFilch.Caught.Tick: a dead Harry is killed (stateDead) and Filch stands (Idle); DormantCheckTick.
            /// Not the original (co-op): any dead party Harry (the original: playerharry).
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SneakFilch)a;
                foreach (var h in new System.Collections.Generic.List<baseHarry>(self.Party()))
                {
                    if (h.HarryIsDead())
                    {
                        h.KillHarry(true);
                        self.GotoState("idle");
                        break;
                    }
                }
                self.DormantCheckTick();
            }

            static readonly string[] _labels = { "Begin", "killloop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.SneakFilch.Caught code: 'look', stop; wait (1 s steps) while Harry is in a cut scene; stop in place
            /// (MoveTo own location with no turning); freeze Harry facing him (harryfrozen, no turning), reveal him, turn
            /// to him; talk with C6 or B2 (Rand(2)); 1 s; scold (curse) 2 s; then KillHarry every second.
            /// Not the original (co-op, M4.4 §0.3): the freeze, reveal and kill apply to every player Harry; Filch turns
            /// to the Harry he caught.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SneakFilch)a;
                switch (pc)
                {
                    case 0: // Begin:
                        self.LoopAnim("look");
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        if (self.PartyInCutScene())
                        {
                            self.Sleep(1.0f);
                            return 100;
                        }
                        self.Disable("bump");
                        self.GroundSpeed = self.OldGroundspeed;
                        self.OldYaw = self.RotationRate.Yaw;
                        self.RotationRate.Yaw = 0;
                        self.MoveTo(self.Location);
                        return 101;
                    case 100:
                        goto case 0;
                    case 101:
                        self.RotationRate.Yaw = UMath.Ftol(self.OldYaw);
                        self.FreezeParty(true);
                        self.RevealHarry();
                        self.TurnToward(self.TargetHarry);
                        return 102;
                    case 102:
                        self.PlayAnim("trans2talk");
                        self.FinishAnim();
                        return 103;
                    case 103:
                        self.LoopAnim("talk");
                        switch (self.Rand(2))
                        {
                            case 0: self.soundDurration = UMath.Ftol(self.PlayerHarry != null ? self.PlayerHarry.theNarrator.DeliverDialog("142FilchC6") : 0f); break;
                            default: self.soundDurration = UMath.Ftol(self.PlayerHarry != null ? self.PlayerHarry.theNarrator.DeliverDialog("142FilchB2") : 0f); break;
                        }
                        self.Sleep(1.0f);
                        return 104;
                    case 104:
                        self.FinishAnim();
                        return 105;
                    case 105:
                        self.PlayAnim("transfromtalk");
                        self.FinishAnim();
                        return 106;
                    case 106:
                        self.PlayAnim("trans2curse");
                        self.FinishAnim();
                        return 107;
                    case 107:
                        self.LoopAnim("curse");
                        self.Sleep(2.0f);
                        return 108;
                    case 108:
                        self.FinishAnim();
                        return 109;
                    case 109:
                        self.PlayAnim("transfromcurse");
                        self.FinishAnim();
                        return 1;
                    case 1: // killloop:
                        self.KillParty();
                        self.LoopAnim("breathe");
                        self.Sleep(1.0f);
                        return 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Hub4.SneakNorris (work/hp1/src/Hub4/SneakNorris.uc) (M4.4): Mrs Norris jumps between 'jump'
    /// PatrolPoints (stateJump: a hand-made ballistic MoveSmooth with fCatGravity), looks around now and then (Rand(20)
    /// at each point, Rand(6) hiss/screech), and catches Harry (hiss, sit, KillHarry every second).
    /// </summary>
    public partial class SneakNorris
    {
        /// <summary>
        /// Hub4.SneakNorris.PerformJump: the jump velocity — with bCalcTrajectory the horizontal speed fJumpHorizSpeed
        /// over the X distance between the points (only X, as written) and the vertical speed that reaches the height
        /// difference under fCatGravity (+0.5); else the origin point's speeds or the defaults; turned by her rotation;
        /// the animation rate from the time in the air; PHYS_None (Tick moves her). The overshoot reference
        /// fShortestDestDistance is compared, not assigned, in the original (kept).
        /// </summary>
        public virtual void PerformJump()
        {
            float ftempX = 0.0f, ftempY = 0.0f, ftempZ = 0.0f;
            if (bCalcTrajectory)
            {
                float fDeltaX = Abs(JumpOrigin.Location.X - JumpDest.Location.X);
                float fDeltaZ = JumpDest.Location.Z - JumpOrigin.Location.Z;
                ftempX = fJumpHorizSpeed;
                float fDeltaTime = fDeltaX / ftempX;
                if (fDeltaZ > 0f) ftempZ = (fDeltaZ + ((0.5f * fCatGravity) * (fDeltaTime * fDeltaTime))) / fDeltaTime;
                if (ftempZ < 0f) ftempZ = 0f;
                ftempZ += 0.5f;
            }
            else
            {
                ftempX = JumpOrigin.fJumpHorizSpeed > 0f ? JumpOrigin.fJumpHorizSpeed : fJumpHorizSpeed;
                ftempZ = JumpOrigin.fJumpVertSpeed > 0f ? JumpOrigin.fJumpVertSpeed : fJumpVertSpeed;
            }
            JumpMoveVector = Rot(new Vector(ftempX, ftempY, ftempZ), Rotation);
            float TimeInAirScalar = ftempZ / DefaultJumpVertSpeed;
            float s = JumpOrigin.fJumpAnimMultiplier > 0f ? JumpOrigin.fJumpAnimMultiplier : fJumpAnimMultiplier;
            JumpAnimSpeed = 0.25f / TimeInAirScalar * s;
            fJumpZ = Location.Z;
            bJumpAligned = true;
            SetPhysics(EPhysics.PHYS_None);
        }

        /// <summary>Hub4.SneakNorris.default.fJumpVertSpeed (700; the original divides by the class default).</summary>
        const float DefaultJumpVertSpeed = 700f;

        /// <summary>
        /// Hub4.SneakNorris.PostPawnAtPatrolPoint: BaseSneakActor's ('breathe' → Idle); a 'jump' point starts a jump
        /// to the next point; otherwise one in 20 (Rand(20) == 1) she looks around.
        /// </summary>
        public override void PostPawnAtPatrolPoint(PatrolPoint CurrentP, PatrolPoint NextP)
        {
            base.PostPawnAtPatrolPoint(CurrentP, NextP);
            if (CurrentP != null && CurrentP.PatrolAnim == "jump")
            {
                JumpOrigin = CurrentP;
                JumpDest = NextP;
                bJumpAligned = false;
                GotoState("stateJump");
            }
            else if (Rand(20) == 1) GotoState("LookAround");
        }

        /// <summary>The landing of stateJump: walking again, patrol on from the jump's destination.</summary>
        void JumpLand()
        {
            SetPhysics(EPhysics.PHYS_Walking);
            bJumpAligned = false;
            navP = JumpDest;
            GotoState("patrol");
        }

        /// <summary>state Hub4.SneakNorris.stateJump.</summary>
        public partial class stateJump
        {
            /// <summary>
            /// Hub4.SneakNorris.stateJump.Tick: track the largest distance to the destination; once aligned, MoveSmooth by
            /// the jump vector·dt and pull it down by fCatGravity·dt until within 32 of the destination, then land
            /// (the overshoot branch lands too).
            /// </summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (SneakNorris)a;
                float d = VSize(self.Location - LocationOf(self.JumpDest));
                if (self.fShortestDestDistance < d) self.fShortestDestDistance = d;
                if (!self.bJumpAligned) return;
                if (VSize(self.Location - LocationOf(self.JumpDest)) > 32f)
                {
                    self.MoveSmooth(self.JumpMoveVector * dtime);
                    var v = self.JumpMoveVector;
                    v.Z = v.Z - (self.fCatGravity * dtime);
                    self.JumpMoveVector = v;
                }
                else self.JumpLand();   // the overshoot test (distance − largest > 64) and the arrival do the same
            }

            /// <summary>Hub4.SneakNorris.stateJump.HitWall: land (patrol).</summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) => ((SneakNorris)a).JumpLand();

            /// <summary>Hub4.SneakNorris.stateJump.Bump: a player Harry → walking, Caught.</summary>
            public override void Bump(Actor a, Actor Other)
            {
                var self = (SneakNorris)a;
                if (self.IsPartyHarry(Other))
                {
                    self.SetPhysics(EPhysics.PHYS_Walking);
                    self.Disable("bump");
                    self.SneakTarget = Other as baseHarry;
                    self.GotoState("Caught");
                }
            }

            /// <summary>Hub4.SneakNorris.stateJump.EndState: 'jump2stand' at the jump's animation rate, tween 0.1.</summary>
            public override void EndState(Actor a)
            {
                var self = (SneakNorris)a;
                self.PlayAnim("jump2stand", self.JumpAnimSpeed, 0.1f);
            }

            static readonly string[] _labels = { "begin", "LoopPoint" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.SneakNorris.stateJump code: face the destination, 'stand2jump', 0.5 s, PerformJump, loop 'jump'.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SneakNorris)a;
                switch (pc)
                {
                    case 0:
                        self.TurnToward(self.JumpDest);
                        return 100;
                    case 100:
                        self.PlayAnim("stand2jump");
                        self.Sleep(0.5f);
                        return 101;
                    case 101:
                        self.PerformJump();
                        self.FinishAnim();
                        return 102;
                    case 102:
                        self.LoopAnim("jump");
                        goto case 1;
                    case 1: // LoopPoint:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.SneakNorris.LookAround: a hiss or screech (two of Rand(6)), look 3 s.</summary>
        public new partial class LookAround
        {
            /// <summary>Hub4.SneakNorris.LookAround.Bump: a player Harry → Caught.</summary>
            public override void Bump(Actor a, Actor Other) => ((BaseSneakActor)a).BumpCatch(Other);

            /// <summary>Hub4.SneakNorris.LookAround.Tick: Super.Tick (BaseSneakActor.LookAround's), then the checks again.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SneakNorris)a;
                base.Tick(a, DeltaTime);
                self.DormantCheckTick();
                self.FindHarryTick(DeltaTime);
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.SneakNorris.LookAround code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SneakNorris)a;
                switch (pc)
                {
                    case 0:
                        self.GroundSpeed = self.OldGroundspeed;
                        if (self.CurrentRunToLocation == LocationOf(self.LastBaseStation))
                            self.DesiredRotation = self.LastBaseStation != null ? self.LastBaseStation.Rotation : Rotator.Zero;
                        switch (self.Rand(6))
                        {
                            case 0: self.PlaySound("HPSounds.critters2_sfx.msnorris_hiss", Hp1Slot.Talk, 3.2f, true, 2000.0f, 1.0f); break;
                            case 1: self.PlaySound("HPSounds.critters2_sfx.msnorris_screech", Hp1Slot.Talk, 3.2f, true, 2000.0f, 1.0f); break;
                        }
                        self.LoopAnim("look");
                        self.Sleep(3.0f);
                        return 1;
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        if (self.bFollowPatrolPoints) self.GotoState("patrol");
                        else self.RunToPredeterminedPoint(self.LastBaseStation);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.SneakNorris.Caught.</summary>
        public new partial class Caught
        {
            static readonly string[] _labels = { "Begin", "killloop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.SneakNorris.Caught code: stop in place (no turning), freeze Harry facing her, reveal him, turn to him,
            /// hiss (SLOT_Talk, no override), sit; then KillHarry every second.
            /// Not the original (co-op, M4.4 §0.3): the freeze, reveal and kill apply to every player Harry.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SneakNorris)a;
                switch (pc)
                {
                    case 0:
                        self.GroundSpeed = self.OldGroundspeed;
                        self.OldYaw = self.RotationRate.Yaw;
                        self.RotationRate.Yaw = 0;
                        self.MoveTo(self.Location);
                        return 100;
                    case 100:
                        self.RotationRate.Yaw = UMath.Ftol(self.OldYaw);
                        self.FreezeParty(false);
                        self.RevealHarry();
                        self.TurnToward(self.TargetHarry);
                        return 101;
                    case 101:
                        self.PlayAnim("hiss");
                        self.PlaySound("HPSounds.critters2_sfx.msnorris_hiss", Hp1Slot.Talk, 3.2f, true, 2000.0f, 1.0f);
                        self.FinishAnim();
                        return 102;
                    case 102:
                        self.PlayAnim("stand2sit");
                        self.FinishAnim();
                        return 103;
                    case 103:
                        self.LoopAnim("sit");
                        goto case 1;
                    case 1: // killloop:
                        self.Sleep(1.0f);
                        return 104;
                    case 104:
                        self.KillParty();
                        goto case 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of Hub4.InvisibilityCloak (work/hp1/src/Hub4/InvisibilityCloak.uc) (not placed on the HP1 maps).</summary>
    public partial class InvisibilityCloak
    {
        /// <summary>Hub4.InvisibilityCloak.PreBeginPlay: Super; a jellyglow particle; Touch on.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            cloakparticle = Spawn(typeof(HPParticle.Jellyglow));
            Enable("Touch");
        }

        /// <summary>
        /// Hub4.InvisibilityCloak.Touch: Harry picks it up — the first player InvisibleHarry gets the cloak — and it goes.
        /// Not the original (co-op, M4.4 §0.2): any player Harry picks it up and every player InvisibleHarry gets it.
        /// </summary>
        public override void Global_Touch(Actor Other)
        {
            if (Other == PlayerHarry || CoopTargets.IsPlayerHarry(this, Other))
            {
                Disable("Touch");
                foreach (var InvisHarry in AllActors<InvisibleHarry>())
                    if (InvisHarry.bIsPlayer && CoopTargets.IsPlayerHarry(this, InvisHarry)) InvisHarry.bHasCloak = true;
                GotoState("killcloak");
            }
        }

        /// <summary>state Hub4.InvisibilityCloak.killcloak.</summary>
        public partial class killcloak
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.InvisibilityCloak.killcloak code: the glow goes, a jellybean_pickup sparkle, the cloak is destroyed.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (InvisibilityCloak)a;
                if (pc != 0) { self.Sleep(1f); return 1; }
                self.cloakparticle?.Destroy();
                self.cloakparticle = self.Spawn(typeof(HPParticle.Jellybean_Pickup));
                self.Destroy();
                return Stop;
            }
        }
    }
}
