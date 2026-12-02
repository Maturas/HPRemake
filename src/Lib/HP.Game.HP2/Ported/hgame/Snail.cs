using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.5: Ch1Rictusempra's orange snails — hgame.orangesnail (patrols leaving an acid trail, rams Harry when it sees him,
// Rictusempra stuns it, Flipendo then pushes it) and hgame.SnailTrail (trail segments that hurt Harry). Golden: h2_5
// ch1_snail (H25CreatureTests).

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.orangesnail.</summary>
    public partial class orangesnail
    {
        static float SnailTrailRadius => 10f;   // hgame.SnailTrail.default.CollisionRadius

        public override void Global_PostBeginPlay()
        {
            if (nMaxTrailSegments > TRAIL_ARRAY_SIZE) nMaxTrailSegments = TRAIL_ARRAY_SIZE;
        }

        /// <summary>hgame.orangesnail.Tick: Characters', the trail, the stun and after-cut countdowns.</summary>
        public override void Global_Tick(float fDeltaTime)
        {
            base.Global_Tick(fDeltaTime);
            DoTrailUpdates(fDeltaTime);
            if (fStunTimeLeft > 0f)
            {
                fStunTimeLeft -= fDeltaTime;
                if (fStunTimeLeft < 0f) fStunTimeLeft = 0f;
            }
            if (bCutInProgress && fCountdownAfterCut > 0f)
            {
                fCountdownAfterCut -= fDeltaTime;
                if (fCountdownAfterCut <= 0f) { bCutInProgress = false; fCountdownAfterCut = 0f; }
            }
        }

        public override void Global_Falling()
        {
            base.Global_Falling();
            EndTrail();
        }

        public override void Global_Landed(Vector HitNormal)
        {
            base.Global_Landed(HitNormal);
            PlaySound(new ObjRef("HPSounds.Critters_sfx.snail_land"), SoundSlot.None);
            if (IsInState("patrol") || IsInState("RamHarry")) StartTrail();
        }

        public virtual void Global_SetGroundSpeed() => GroundSpeed = nEctoplasmTouchCount >= 1 ? fGroundspeedEcto : fGroundspeedNormal;

        public virtual void HarrySteppedOnTrail(Vector vTrailLocation) => DoSnailDamage("SnailTrail", vTrailLocation, IsInState("RamHarry"));

        /// <summary>hgame.orangesnail.DoSnailDamage: not during (and 3 s after) cut scenes, at most once per fTrailDamageWait:
        /// trail / body / ram damage to Harry.</summary>
        public virtual void DoSnailDamage(Name nameDamage, Vector vDamageLoc, bool bCuttingHarryOff)
        {
            if (bCutInProgress || !bAllowSnailDamage) return;
            int nDamage = nameDamage == "SnailTrail" ? nTrailDamage : bCuttingHarryOff ? nRamBodyDamage : nNormalBodyDamage;
            (CoopStruck != null && !CoopStruck.bDeleteMe ? CoopStruck : PlayerHarry).TakeDamage(nDamage, this, vDamageLoc, Vector.Zero, nameDamage);   // co-op: Coop.cs
            CoopStruck = null;
            if (nameDamage == "SnailTrail") PlaySound(new ObjRef("HPSounds.FootSteps.HAR_acid_burn" + (Rand(3) + 1)));
            else
            {
                float v = RandRange(0.8f, 1.0f), p = RandRange(0.8f, 1.1f);
                PlaySound(new ObjRef("HPSounds.Critters_sfx.snail_ouch2"), SoundSlot.None, v, false, null, p);
            }
            bAllowSnailDamage = false;
        }

        /// <summary>hgame.orangesnail.DoTrailUpdates: a trail segment (from the ring of nMaxTrailSegments) every 0.8 trail
        /// radius moved on the ground; the damage cool-down.</summary>
        public virtual void DoTrailUpdates(float fDeltaTime)
        {
            int nTrailRadius = (int)SnailTrailRadius;
            if (bLeaveTrail && Physics != EPhysics.PHYS_Falling && VSize(Location - vLastTrailSpawnLoc) > nTrailRadius * 0.8f)
            {
                var vTrailLocation = Location;
                vTrailLocation.Z -= CollisionHeight;
                if (arrayTrail[nCurrTrailSlot] == null)
                {
                    arrayTrail[nCurrTrailSlot] = Spawn(typeof(SnailTrail), null, default, vTrailLocation, new Rotator(0, 0, -16320)) as SnailTrail;
                    arrayTrail[nCurrTrailSlot]?.SetSpawnProps(this, fTrailDuration, fTrailShrinkAfter);
                }
                arrayTrail[nCurrTrailSlot]?.StartUsing(vTrailLocation);
                vLastTrailSpawnLoc = Location;
                nCurrTrailSlot++;
                if (nCurrTrailSlot >= nMaxTrailSegments) nCurrTrailSlot = 0;
            }
            if (!bAllowSnailDamage)
            {
                fTimeSinceSnailDamage += fDeltaTime;
                if (fTimeSinceSnailDamage >= fTrailDamageWait) { bAllowSnailDamage = true; fTimeSinceSnailDamage = 0f; }
            }
        }

        public virtual void StartTrail() => bLeaveTrail = true;

        public virtual void EndTrail()
        {
            bLeaveTrail = false;
            for (int i = 0; i < nMaxTrailSegments; i++) arrayTrail[i]?.StopUsing();
        }

        public override bool Global_HandleSpellFlipendo(baseSpell spell, Vector vHitLocation)
        {
            PlaySnailHitSound();
            base.Global_HandleSpellFlipendo(spell, vHitLocation);
            GotoState("Pushed");
            return true;
        }

        public override bool HandleSpellRictusempra(baseSpell spell, Vector vHitLocation)
        {
            PlaySnailHitSound();
            EndTrail();
            base.HandleSpellRictusempra(spell, vHitLocation);
            GotoState("Stunned");
            return true;
        }

        public virtual void PlaySnailHitSound()
        {
            int r = Rand(3);
            PlaySound(new ObjRef(r == 0 ? "HPSounds.Critters_sfx.snail_ouch1_A" : r == 1 ? "HPSounds.Critters_sfx.snail_ouch1_B" : "HPSounds.Critters_sfx.snail_ouch1_C"), SoundSlot.None);
        }

        public override void PlayerCutCapture()
        {
            fCountdownAfterCut = 0f;
            bCutInProgress = true;
            if (IsInState("RamHarry")) GotoState("patrol");
        }

        public override void PlayerCutRelease() => fCountdownAfterCut = fDONT_ATTACK_AFTER_CUT_TIME;

        public override void Global_Bump(Actor Other)
        {
            if (!CoopIsPartyHarry(Other)) return;   // Not the original (co-op, O2 round 3b): the Harry it bumped (Coop.cs)
            CoopStruck = Other as harry;
            DoSnailDamage("Snail", Location, IsInState("RamHarry"));
            GotoState("BumpedHarryPart1");
        }

        public override void Global_Touch(Actor Other)
        {
            if (Other is Ectoplasma) { nEctoplasmTouchCount++; SetGroundSpeed(); }
        }

        public override void Global_UnTouch(Actor Other)
        {
            if (Other is Ectoplasma)
            {
                if (--nEctoplasmTouchCount <= 0) nEctoplasmTouchCount = 0;
                SetGroundSpeed();
            }
        }

        /// <summary>state patrol (auto; Characters' patrol walk): after 3 s of patrolling it rams a Harry it can see; a
        /// slither sound every 3–8 s.</summary>
        public new partial class patrol
        {
            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (orangesnail)a;
                self.Global_Tick(fDeltaTime);
                self.fPatrolTime += fDeltaTime;
                if (self.bAllowRam && !self.bCutInProgress && self.CanSee(self.PlayerHarry) && self.fPatrolTime >= PATROL_BEFORE_RAM_TIME)
                    self.GotoState("RamHarry");
            }

            public override void Timer(Actor a)
            {
                var self = (orangesnail)a;
                self.SetTimer(self.RandRange(3.0f, 8.0f), false);
                string s = self.Rand(2) == 0 ? "HPSounds.Critters_sfx.snail_slither1" : "HPSounds.Critters_sfx.snail_slither2";
                self.PlaySound(new ObjRef(s), SoundSlot.None, null, false, 1000f, self.RandRange(0.8f, 1.1f));
            }

            public override void BeginState(Actor a)
            {
                var self = (orangesnail)a;
                ((Actor.ActorState)ClassStates.For(typeof(Characters)).Find("patrol")).BeginState(self);   // Super.BeginState
                self.SetGroundSpeed();
                self.StartTrail();
                self.fPatrolTime = 0f;
                self.SetTimer(self.RandRange(3.0f, 8.0f), false);
            }

            public override void EndState(Actor a) => a.SetTimer(0f, false);
        }

        public partial class Pushed
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (orangesnail)a;
                self.Global_Landed(HitNormal);   // Super.Landed (orangesnail's global)
                self.PlaySound(new ObjRef("HPSounds.Critters_sfx.snail_land"), SoundSlot.None);
                self.GotoState("RecoverFromPush");
            }
            public override int Code(Actor a, int pc) { a.PlayAnim(new Name("Idle")); return Stop; }
        }

        public partial class RecoverFromPush
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (orangesnail)a;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.LoopAnim(new Name("Stunned"));
                        if (self.fStunTimeLeft > 0f) { self.Sleep(self.fStunTimeLeft); return 1; }
                        goto case 1;
                    case 1:
                        self.eVulnerableToSpell = ESpellType.SPELL_Rictusempra;
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Stunned: fStunDuration (15 s) Flipendo-vulnerable: a spin, then dazed.</summary>
        public partial class Stunned
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (orangesnail)a;
                switch (pc)
                {
                    case 0:
                        self.fStunTimeLeft = self.fStunDuration;
                        self.eVulnerableToSpell = ESpellType.SPELL_Flipendo;
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.PlayAnim(new Name("spin"));
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.LoopAnim(new Name("Stunned"));
                        self.Sleep(self.fStunTimeLeft);
                        return 2;
                    case 2:
                        self.eVulnerableToSpell = ESpellType.SPELL_Rictusempra;
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state RamHarry: at ram speed straight at where Harry is (a cry), then idle 0.5 s; a wall ends it.</summary>
        public partial class RamHarry
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void SetGroundSpeed(orangesnail self) => self.GroundSpeed = self.nEctoplasmTouchCount >= 1 ? self.fGroundspeedEctoRam : self.fGroundspeedRam;

            public override void BeginState(Actor a)
            {
                var self = (orangesnail)a;
                // Super.BeginState: the global (empty) BeginState of the class (the state does not extend patrol).
                self.StartTrail();
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) => a.GotoState("patrol");

            public override void EndState(Actor a)
            {
                var self = (orangesnail)a;
                self.StopSound(self.soundAttackCry, SoundSlot.None);
                self.StopSound(self.soundWarningCry, SoundSlot.None);
            }

            public override int Code(Actor a, int pc)
            {
                var self = (orangesnail)a;
                switch (pc)
                {
                    case 0:
                        self.TurnToward(self.PlayerHarry);
                        return 1;
                    case 1:
                        self.SetGroundSpeed();
                        var s = self.Rand(2) == 0 ? self.soundAttackCry : self.soundWarningCry;
                        float v = self.RandRange(0.8f, 1.0f), p = self.RandRange(0.8f, 1.1f);
                        self.PlaySound(s, SoundSlot.None, v, false, null, p);
                        self.MoveTo(self.PlayerHarry.Location);
                        return 2;
                    case 2:
                        self.PlayAnim(new Name("Idle"));
                        self.Sleep(0.5f);
                        return 3;
                    case 3:
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state BumpedHarryPart1: back 15 uu against its motion, a fresh trail.</summary>
        public partial class BumpedHarryPart1
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override Vector GetAboutFaceVector(orangesnail self) => self.Location + Normal(self.Velocity) * -15f;
            public override int Code(Actor a, int pc)
            {
                var self = (orangesnail)a;
                switch (pc)
                {
                    case 0:
                        self.vTemp = self.GetAboutFaceVector();
                        self.EndTrail();
                        self.StartTrail();
                        self.MoveTo(self.vTemp);
                        return 1;
                    case 1:
                        self.GotoState("BumpedHarryPart2");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state BumpedHarryPart2: retreat 100–200 uu along its motion, patrol.</summary>
        public partial class BumpedHarryPart2
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override Vector GetDestVector(orangesnail self)
            {
                var vDest = Normal(self.Velocity);
                int n = (int)self.RandRange(self.nBumpRetreatMin, self.nBumpRetreatMax);
                return self.Location + vDest * n;
            }
            public override int Code(Actor a, int pc)
            {
                var self = (orangesnail)a;
                switch (pc)
                {
                    case 0:
                        self.MoveTo(self.GetDestVector());
                        return 1;
                    case 1:
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.SnailTrail: a trail segment that shrinks away and burns Harry when he steps on it.</summary>
    public partial class SnailTrail
    {
        public virtual void SetSpawnProps(orangesnail parentInSnail, float fInTrailDuration, float fInShrinkAfter)
        {
            parentSnail = parentInSnail;
            fTrailDuration = fInTrailDuration;
            fShrinkAfter = fInShrinkAfter;
        }

        public virtual void StartUsing(Vector vLoc)
        {
            fCountDown = fTrailDuration;
            DrawScale = fStartDrawScale;
            SetCollision(true, bBlockActors, bBlockPlayers);
            SetLocation(vLoc);
            bHidden = false;
        }

        public virtual void StopUsing()
        {
            bHidden = true;
            SetCollision(false, bBlockActors, bBlockPlayers);
        }

        public override void Global_Tick(float fDelta)
        {
            if (fCountDown <= 0f) StopUsing();
            else if (!bHidden)
            {
                if (fTrailDuration - fCountDown >= fShrinkAfter) DrawScale = fCountDown / (fTrailDuration - fShrinkAfter) * fStartDrawScale;
                fCountDown -= fDelta;
            }
        }

        public partial class ComeStepOnMeHarry
        {
            public override void Touch(Actor a, Actor Other)
            {
                var self = (SnailTrail)a;
                self.Global_Touch(Other);
                if (!(Other is harry)) return;
                if (self.parentSnail != null) self.parentSnail.CoopStruck = (harry)Other;   // Not the original (co-op, O2 round 3b): the Harry on the trail
                self.parentSnail?.HarrySteppedOnTrail(self.Location);
            }
        }
    }
}
