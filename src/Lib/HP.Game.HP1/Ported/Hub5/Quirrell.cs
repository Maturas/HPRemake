using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HarryPotter;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hub5
{
    /// <summary>Rotator arithmetic of the UnrealScript natives the Quirrell ports use (each component through the x87, truncated).</summary>
    static class RotMath
    {
        /// <summary>rotator * float (native 287).</summary>
        public static Rotator Mul(Rotator r, float s) =>
            new Rotator(UMath.Ftol((float)((double)r.Pitch * s)), UMath.Ftol((float)((double)r.Yaw * s)), UMath.Ftol((float)((double)r.Roll * s)));

        /// <summary>rotator / float (native 289).</summary>
        public static Rotator Div(Rotator r, float s) =>
            new Rotator(UMath.Ftol((float)((double)r.Pitch / s)), UMath.Ftol((float)((double)r.Yaw / s)), UMath.Ftol((float)((double)r.Roll / s)));

        /// <summary>rotator + rotator (native 316).</summary>
        public static Rotator Add(Rotator a, Rotator b) => new Rotator(a.Pitch + b.Pitch, a.Yaw + b.Yaw, a.Roll + b.Roll);

        /// <summary>Normalize(rotator) (FRotator::Normalize): each component into −32768..32767.</summary>
        public static Rotator Normalize(Rotator r)
        {
            static int N(int v) { v &= 65535; return v > 32767 ? v - 65536 : v; }
            return new Rotator(N(r.Pitch), N(r.Yaw), N(r.Roll));
        }

        /// <summary>int += float (UnrealScript converts the float operand to int first: truncation).</summary>
        public static int AddF(int a, float b) => a + UMath.Ftol(b);
    }

    /// <summary>
    /// Hand port of Hub5.BaseBossQuirrel (work/hp1/src/Hub5/BaseBossQuirrel.uc): Voldemort's straight spell, optionally
    /// aimed ahead of Harry (AdjustAimLookAhead at the spell's 575 uu/s).
    /// Co-op (M4.5 §0.4): "Harry" is the nearest player Harry.
    /// </summary>
    public partial class BaseBossQuirrel
    {
        /// <summary>The Harry a Quirrell aims at: the nearest player Harry (co-op, labelled); with one player playerHarry.</summary>
        internal baseHarry QTarget => CoopTargets.Nearest(this) ?? PlayerHarry;

        /// <summary>
        /// Hub5.BaseBossQuirrel.ShootStraightSpellAtHarry: select spellVoldemortStraight; with look-ahead turn toward the
        /// meeting point for the duration of the cast, else cast along the current aim.
        /// </summary>
        public virtual void ShootStraightSpellAtHarry(bool bDoLookAhead)
        {
            var wand = Weapon as baseWand;
            wand?.SelectSpell(typeof(spellVoldemortStraight));
            if (bDoLookAhead)
            {
                var h = QTarget;
                Vector v = AdjustAimLookAhead(LocationOf(h), (h != null ? h.Velocity : Vector.Zero) * 1.0f, Location, 575f);
                Rotator r = Rotation;
                SetRotation(ToRotator(v));
                wand?.CastSpell(null);
                SetRotation(r);
            }
            else wand?.CastSpell(null);
        }

        /// <summary>Quirrell's wand (both fights): spawned, carried, ammo, FireOffset 50 below.</summary>
        internal baseWand GiveQuirrellWand()
        {
            var weap = Spawn<baseWand>();
            if (weap == null) return null;
            weap.BecomeItem();
            weap.SetOwner(this);          // AddInventory
            if (Weapon == null)           // WeaponSet
            {
                Weapon = weap;
                weap.RaiseUp(null);
            }
            weap.GiveAmmo(this);
            weap.FireOffset = new Vector(0f, 0f, -50f);
            return weap;
        }
    }

    /// <summary>
    /// Hand port of Hub5.BossQuirrelFlip (work/hp1/src/Hub5/BossQuirrelFlip.uc), Quirrell behind the four Flipendo blocks
    /// (GridMovers) on Lev5_Final: active, he alternately shoots straight spells at a visible Harry (look-ahead, ever
    /// faster) and Flipendos the nearest pushed-forward block back toward Harry.
    /// Co-op (M4.5 §0.4): he faces and shoots at the nearest player Harry.
    /// </summary>
    public partial class BossQuirrelFlip
    {
        /// <summary>
        /// Hub5.BossQuirrelFlip.PostBeginPlay (no Super): the wand; the block end nav point (ClosestBlockPosNavPointTag);
        /// the blocks tagged BlocksTag (up to 4) and the first block's start Y.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            GiveQuirrellWand();
            aBlockEndPos = null;
            if (!ClosestBlockPosNavPointTag.IsNone)
                foreach (var n in AllActors<NavigationPoint>(ClosestBlockPosNavPointTag)) { aBlockEndPos = n; break; }
            int i = 0;
            foreach (var a in AllActors<Actor>(BlocksTag))
            {
                if (i < aFlipBlock.Length) aFlipBlock[i] = a;   // out-of-range writes are ignored (logged) by UnrealScript
                i++;
            }
            fBlockStartPosY = aFlipBlock[0] != null ? aFlipBlock[0].Location.Y : 0f;
        }

        /// <summary>Hub5.BossQuirrelFlip.Trigger: toggle active (statePause) / idle. Not the original (co-op): the encounter for every Harry.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bQuirrelActive) GotoState("stateIdle");
            else
            {
                GotoState("statePause");
                StartCoopEncounterForOtherHarrys();
            }
            bQuirrelActive = !bQuirrelActive;
        }

        /// <summary>Hub5.BossQuirrelFlip.Tick: face Harry (no pitch). Not the original (co-op): the nearest player Harry.</summary>
        public override void Global_Tick(float dtime)
        {
            Rotator r = ToRotator(LocationOf(QTarget) - Location);
            r.Pitch = 0;
            DesiredRotation = r;
        }

        /// <summary>Hub5.BossQuirrelFlip.AdjustAim: straight ahead without a shoot target, else at vShootTarget.</summary>
        public override Rotator AdjustAim(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget)
            => vShootTarget == Vector.Zero ? Rotation : ToRotator(vShootTarget - Location);

        /// <summary>state Hub5.BossQuirrelFlip.statePause.</summary>
        public partial class statePause
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.BossQuirrelFlip.statePause code: breathe, wait fSleepTime; Harry visible and more than 175 off his Y
            /// line → shoot at Harry; else wait the rest of 4–6 s and shoot a block.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossQuirrelFlip)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("breathe");
                        self.Sleep(self.fSleepTime);
                        return 1;
                    case 1:
                        {
                            self.bLastHarryVisible = self.bHarryVisible;
                            var h = self.QTarget;
                            self.bHarryVisible = h != null && self.LineOfSightTo(h);
                            if (self.bHarryVisible && Abs(LocationOf(h).Y - self.Location.Y) > 175f)
                            {
                                self.GotoState("stateShootHarry");
                                return Stop;
                            }
                            self.fSleepTime = 4.0f + 2.0f * self.FRand() - self.fSleepTime;
                            self.fSleepTime = System.Math.Max(0f, self.fSleepTime);
                            self.Sleep(self.fSleepTime);
                            return 2;
                        }
                    case 2:
                        self.GotoState("stateShootBlock");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.BossQuirrelFlip.stateShootHarry.</summary>
        public partial class stateShootHarry
        {
            /// <summary>
            /// Hub5.BossQuirrelFlip.stateShootHarry.BeginState: more than 7 rapid shots count as "not seen last time";
            /// not seen last time → 3.25 s between shots, counter reset.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (BossQuirrelFlip)a;
                if (++self.RapidShotCounter > 7) self.bLastHarryVisible = false;
                if (!self.bLastHarryVisible)
                {
                    self.fTimeBetweenShots = 3.25f;
                    self.RapidShotCounter = 0;
                }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.BossQuirrelFlip.stateShootHarry code: straight spell, 'cast' at 2; wait 0.4 s (or jump into the anim
            /// and wait fTimeBetweenShots when that is shorter); shoot with look-ahead; the spell then tracks Harry; the
            /// next pause, the gap halves.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossQuirrelFlip)a;
                switch (pc)
                {
                    case 0:
                        (self.Weapon as baseWand)?.SelectSpell(typeof(spellVoldemortStraight));
                        self.PlayAnim("cast", 2.0f, 0.1f);
                        if (self.fTimeBetweenShots >= 0.4f) self.Sleep(0.4f);
                        else
                        {
                            self.AnimFrame = (1f - self.fTimeBetweenShots / 0.4f) * 0.5f;
                            self.Sleep(self.fTimeBetweenShots);
                        }
                        return 1;
                    case 1:
                        self.vShootTarget = Vector.Zero;
                        self.ShootStraightSpellAtHarry(true);
                        self.FinishAnim();
                        return 2;
                    case 2:
                        {
                            var wand = self.Weapon as baseWand;
                            if (wand?.LastCastedSpell != null) wand.LastCastedSpell.Target = self.QTarget;
                            self.fSleepTime = System.Math.Max(0f, self.fTimeBetweenShots - 0.4f);
                            self.fTimeBetweenShots = System.Math.Max(0f, self.fTimeBetweenShots * 0.5f);
                            self.GotoState("statePause");
                            return Stop;
                        }
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.BossQuirrelFlip.stateShootBlock.</summary>
        public partial class stateShootBlock
        {
            /// <summary>
            /// Hub5.BossQuirrelFlip.stateShootBlock.BeginState: the target block — the one with the largest (end nav point
            /// Y − block Y) that is still negative and that has left its start row (more than 40); none → no target.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (BossQuirrelFlip)a;
                float closest = -50000f;
                self.aTargetBlock = null;
                for (int i = 0; i < self.NumBlocks && i < self.aFlipBlock.Length; i++)
                {
                    var b = self.aFlipBlock[i];
                    float d = LocationOf(self.aBlockEndPos).Y - LocationOf(b).Y;
                    if (d > closest && d < 0f && Abs(LocationOf(b).Y - self.fBlockStartPosY) > 40f)
                    {
                        self.aTargetBlock = b;
                        closest = d;
                    }
                }
            }

            /// <summary>Hub5.BossQuirrelFlip.stateShootBlock.Tick: nothing (no turning toward Harry).</summary>
            public override void Tick(Actor a, float DeltaTime) { }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.BossQuirrelFlip.stateShootBlock code: no target → pause; turn to the block, Flipendo, 'cast', 0.4 s, cast
            /// at the block (AdjustAim → vShootTarget), wait for the anim, pause.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossQuirrelFlip)a;
                switch (pc)
                {
                    case 0:
                        if (self.aTargetBlock == null)
                        {
                            self.GotoState("statePause");
                            return Stop;
                        }
                        self.TurnTo(self.aTargetBlock.Location);
                        return 1;
                    case 1:
                        (self.Weapon as baseWand)?.SelectSpell(typeof(spellFlip));
                        self.PlayAnim("cast", 2.0f, 0.1f);
                        self.Sleep(0.4f);
                        return 2;
                    case 2:
                        self.vShootTarget = LocationOf(self.aTargetBlock);
                        (self.Weapon as baseWand)?.CastSpell(null);
                        self.FinishAnim();
                        return 3;
                    case 3:
                        self.GotoState("statePause");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>auto state Hub5.BossQuirrelFlip.stateIdle.</summary>
        public partial class stateIdle
        {
            /// <summary>Hub5.BossQuirrelFlip.stateIdle.Tick: nothing.</summary>
            public override void Tick(Actor a, float DeltaTime) { }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub5.BossQuirrelFlip.stateIdle code: breathe, every 10 s again.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.LoopAnim("breathe");
                        a.Sleep(10f);
                        return 0;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Hub5.BossQuirrel (work/hp1/src/Hub5/BossQuirrel.uc), Voldemort-Quirrell in the mirror room of
    /// Lev5_Final: he runs round the mirror between the column slots (NumColumns × (NumPointsBetweenColumns+1) yaw
    /// slots at the radius of the BossRadiusNavPointTag point), alternating runs and volleys of straight spells (phase
    /// two: two volleys and a tracking spell in turn); his own straight spells reflected by the mirror, or a column
    /// Harry topples on him, cost him 10 health; at 40 health, or when the columns are gone, phase two; at 0 he dies
    /// (+60 Gryffindor points, the effects sequence, the defeated event). Voice lines in fixed rotations.
    /// Co-op (M4.5 §0.4): he faces, runs to and shoots at the nearest player Harry; any Harry's death is the party's.
    /// </summary>
    public partial class BossQuirrel
    {
        const float Pi = 3.1415926f;

        /// <summary>
        /// Hub5.BossQuirrel.PostBeginPlay (no Super): the wand with the straight spell; the mirror and the radius nav
        /// point; the first column's yaw and the run radius from the mirror; walk speed in yaw units; the yaw slots;
        /// Quirrell moved onto the radius; his current yaw; his height.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            var weap = GiveQuirrellWand();
            weap?.SelectSpell(typeof(spellVoldemortStraight));
            Mirror m = null;
            foreach (var x in AllActors<Mirror>()) { m = x; break; }
            NavigationPoint n = null;
            foreach (var x in AllActors<NavigationPoint>(BossRadiusNavPointTag)) { n = x; break; }
            MirrorLoc = LocationOf(m);
            Vector v = LocationOf(n) - MirrorLoc;
            v.Z = 0f;
            YawToFirstColumn = ToRotator(v).Yaw;
            RunRadius = VSize(v);
            GSToAngSpeed = 65536.0f / (2.0f * Pi * RunRadius);
            NumYawDestinations = (NumPointsBetweenColumns + 1) * NumColumns;
            NumColumnsLeft = NumColumns;
            v = Location - MirrorLoc;
            v.Z = 0f;
            v = Normal(v);
            v *= RunRadius;
            v = MirrorLoc + v;
            v.Z = Location.Z;
            SetLocation(v);
            CurrentYaw = ToRotator(Location - MirrorLoc).Yaw;
            fBossOriginalZ = Location.Z;
        }

        /// <summary>Hub5.BossQuirrel.Tick (event): unless dead, face Harry (horizontal). Not the original (co-op): the nearest Harry.</summary>
        public override void Global_Tick(float dtime)
        {
            if (!IsInState("stateDead"))
            {
                Vector v = LocationOf(QTarget) - Location;
                v.Z = 0f;
                DesiredRotation = ToRotator(v);
            }
        }

        /// <summary>
        /// Hub5.BossQuirrel.Trigger (event): idle, or in none of the fight states → active (statePause); else idle.
        /// Not the original (co-op): going active starts the encounter for every player Harry.
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (IsInState("stateIdle") || (!IsInState("stateRunToDestinationYaw") && !IsInState("statePause") && !IsInState("stateAttack") && !IsInState("stateHitByColumn")))
            {
                GoActive();
                StartCoopEncounterForOtherHarrys();
            }
            else GotoState("stateIdle");
        }

        /// <summary>Hub5.BossQuirrel.TriggerSpecial: Info 0 = a column was destroyed; none left in phase one → phase two.</summary>
        public override void TriggerSpecial(Actor Other, int Info)
        {
            if (Info == 0)
            {
                NumColumnsLeft--;
                if (NumColumnsLeft <= 0 && bBattlePhaseOne) StartBattlePhaseTwo();
            }
        }

        /// <summary>
        /// Hub5.BossQuirrel.HarryWasHurt: Harry killed → stateHarryDead; else, more than 2 s after the last time, half the
        /// time a gloating emote. Not the original (co-op): any player Harry's death is the party's (M4.3 reading).
        /// </summary>
        public override void HarryWasHurt(bool bHarryWasKilled)
        {
            if (bHarryWasKilled) GotoState("stateHarryDead");
            else if (Level.TimeSeconds - TimeOfLastHarryHurt > 2f)
            {
                if (FRand() < 0.5f) PlayHurtHarryEmote();
            }
        }

        /// <summary>Hub5.BossQuirrel.TakeSpellEffect: a straight spell not his own (reflected) → hit (unless already); true for those.</summary>
        public override bool Global_TakeSpellEffect(baseSpell spell)
        {
            if (spell != null && spell.Instigator != this && spell is spellVoldemortStraight)
            {
                if (!IsInState("stateHitByColumn")) GotoState("stateHitByColumn");
                return true;
            }
            return false;
        }

        /// <summary>Hub5.BossQuirrel.GoActive: statePause.</summary>
        public virtual void GoActive() => GotoState("statePause");

        /// <summary>Hub5.BossQuirrel.GetHealth: Health / 80.</summary>
        public override float GetHealth() => Health / 80.0f;

        /// <summary>
        /// Hub5.BossQuirrel.StartBattlePhaseTwo: phase two, the mid-game event (EventToSendAtMidGameTag), every Hub5Column
        /// disintegrates upward.
        /// </summary>
        public virtual void StartBattlePhaseTwo()
        {
            bBattlePhaseOne = false;
            if (!EventToSendAtMidGameTag.IsNone) TriggerEvent(EventToSendAtMidGameTag, null, this);
            foreach (var column in new List<Hub5Column>(AllActors<Hub5Column>()))
                if (!column.bDeleteMe) column.Disintegrate(column.Location, ToRotator(new Vector(0f, 0f, 1f)));
        }

        /// <summary>Hub5.BossQuirrel.HandleHitByColumn: stateHitByColumn.</summary>
        public virtual void HandleHitByColumn() => GotoState("stateHitByColumn");

        /// <summary>
        /// Hub5.BossQuirrel.DecideNextAction: after shooting run to the slot FindYawToHarry gives (the first time with
        /// the opening line, later a cast line at 20 %); otherwise shoot.
        /// </summary>
        public virtual void DecideNextAction()
        {
            if (bWasJustShooting)
            {
                bWasJustShooting = false;
                DestinationYaw = FindYawToHarry();
                if (!bDidFirstTalk) PlayFirstTalkSpeech();
                else if (FRand() < 0.2f) PlayCastASpellSpeech();
                bDidFirstTalk = true;
                GotoState("stateRunToDestinationYaw");
            }
            else
            {
                bWasJustShooting = true;
                GotoState("stateAttack");
            }
        }

        static int Trunc(float f) => UMath.Ftol(f);

        /// <summary>
        /// Hub5.BossQuirrel.FindYawToHarry: the yaw slots (relative to the first column) of Harry (rounded to the nearest
        /// slot) and Quirrell; behind a column (a slot index multiple of NumPointsBetweenColumns+1) he goes to Harry's
        /// slot, or beside it when Harry is behind a column too; else to Harry's column slot, or beside Harry. Integer
        /// slots from float divisions as UnrealScript converts them (truncation).
        /// </summary>
        public virtual int FindYawToHarry()
        {
            int N = NumYawDestinations;
            float slot = 65536.0f / N;
            int i = (ToRotator(LocationOf(QTarget) - MirrorLoc).Yaw - YawToFirstColumn) & 65535;
            int i1 = Trunc(i + slot / 2.0f);
            i = Trunc(i / slot);
            i1 = Trunc(i1 / slot);
            i1 = i1 % N;
            int i2 = Trunc(((ToRotator(Location - MirrorLoc).Yaw - YawToFirstColumn) & 65535) + slot / 2.0f);
            i2 = Trunc(i2 / slot);
            i2 = i2 % N;
            bool bHarryLeftSide = (i1 - i2 + N) % N < N / 2;
            int step = NumPointsBetweenColumns + 1;
            if (i2 % step == 0)
            {
                if (i1 % step == 0) i = bHarryLeftSide ? (i1 - 1 + N) % N : (i1 + 1) % N;
                else i = i1;
            }
            else
            {
                if (i1 % step == 0) i = i1;
                else i = bHarryLeftSide ? (i1 - 1 + N) % N : (i1 + 1) % N;
            }
            return Trunc(i * 65536.0f / N + YawToFirstColumn);
        }

        /// <summary>Hub5.BossQuirrel.HarryBehindAColumn: a Hub5Column within 20° of the line to Harry.</summary>
        public virtual bool HarryBehindAColumn()
        {
            float c = (float)System.Math.Cos(20.0f * 2.0f * Pi / 360.0f);
            Vector v = Normal(LocationOf(QTarget) - Location);
            foreach (var a in AllActors<Hub5Column>())
                if (Dot(v, Normal(a.Location - Location)) > c) return true;
            return false;
        }

        /// <summary>
        /// Hub5.BossQuirrel.UpdateWalkAnim: by the last move against the facing: 'walk' forward, 'walk_b' backward,
        /// 'strafe_r'/'strafe_l' sideways (fWalkAnimMultiplier, tween 0.5).
        /// </summary>
        public virtual void UpdateWalkAnim()
        {
            Vector vVel = Location - OldLocation;
            vVel.Z = 0f;
            vVel = Normal(vVel);
            Vector vFace = ToVector(Rotation);
            vFace.Z = 0f;
            vFace = Normal(vFace);
            float dp = Dot(vVel, vFace);
            if (dp > 0.707f) LoopAnim("walk", fWalkAnimMultiplier, 0.5f);
            else if (dp < -0.707f) LoopAnim("walk_b", fWalkAnimMultiplier, 0.5f);
            else
            {
                dp = Vector.Cross(vVel, vFace).Z;
                if (dp > 0f) LoopAnim("strafe_r", fWalkAnimMultiplier, 0.5f);
                else LoopAnim("strafe_l", fWalkAnimMultiplier, 0.5f);
            }
        }

        /// <summary>
        /// Hub5.BossQuirrel.CastTrackingSpell: the tracking spell cast within ±30° (Rand(65536/6)) of his facing.
        /// </summary>
        public virtual void CastTrackingSpell()
        {
            var wand = Weapon as baseWand;
            wand?.SelectSpell(typeof(spellVoldemortTracking));
            Rotator rsave = Rotation;
            Rotator r = Rotation;
            r.Yaw += -65536 / 12 + Rand(65536 / 6);
            SetRotation(r);
            wand?.CastSpell(null);
            SetRotation(rsave);
        }

        /// <summary>
        /// Hub5.BossQuirrel.SpawnVoldFireBalls: NumFireBalls fire balls from Quirrell toward Harry ±10000 yaw, pitched up
        /// to 4000, at their fFireBallSpeed. (bShootOneAtHarry is unused.)
        /// </summary>
        public virtual void SpawnVoldFireBalls(int NumFireBalls, bool bShootOneAtHarry)
        {
            int count = NumFireBalls;
            for (int i = 0; i < count; i++)
            {
                Vector v = LocationOf(QTarget) - Location;
                Rotator r = ToRotator(v);
                r.Yaw = RotMath.AddF(r.Yaw, FRand() * 20000f - 10000f);
                r.Pitch = Trunc(FRand() * 4000f);
                v = ToVector(r);
                var a = (HP.Game.HP1.HPParticle.VoldBigFireBall)Spawn(typeof(HP.Game.HP1.HPParticle.VoldBigFireBall));
                if (a != null) a.Velocity = v * a.fFireBallSpeed;
            }
        }

        // ------------------------------------------------------------------------------------------- speech

        void Say(string id, float pitch = 1f)
        {
            ObjRef snd = default; string str = "";
            FindDialog(id, ref snd, ref str);
            PlaySound(snd, Hp1Slot.Misc, null, false, 100000f, pitch);
        }

        ObjRef Emote(string id)
        {
            ObjRef snd = default;
            FindEmote(id, ref snd);
            return snd;
        }

        /// <summary>Hub5.BossQuirrel.PlayFirstTalkSpeech: 147Voldermort22 (radius 100000).</summary>
        public virtual void PlayFirstTalkSpeech()
        {
            TimeOfLastSpeech = Level.TimeSeconds;
            Say("147Voldermort22");
        }

        /// <summary>Hub5.BossQuirrel.PlayCastASpellSpeech: at most every 4 s, the next of nine lines (the first at pitch 0.6, the rest 0.9).</summary>
        public virtual void PlayCastASpellSpeech()
        {
            if (Level.TimeSeconds - TimeOfLastSpeech < 4f) return;
            TimeOfLastSpeech = Level.TimeSeconds;
            float pitch = 0.9f;
            string[] ids = { "147QuirrelMisc2", "BlankVoldermort1", "147Voldermort22", "BlankVoldermort2", "147Voldermort23", "BlankVoldermort3", "147Voldermort21", "BlankVoldermort4", "147Voldermort16" };
            ObjRef snd = default; string str = "";
            if (iCastASpellSpeech >= 0 && iCastASpellSpeech < ids.Length)
            {
                FindDialog(ids[iCastASpellSpeech], ref snd, ref str);
                if (iCastASpellSpeech == 0) pitch = 0.6f;
            }
            PlaySound(snd, Hp1Slot.Misc, null, false, 100000f, pitch);
            if (++iCastASpellSpeech > 8) iCastASpellSpeech = 0;
        }

        /// <summary>Hub5.BossQuirrel.PlayCastingASpellEmote: the next of six emotes (SLOT_Misc, radius 100000).</summary>
        public virtual void PlayCastingASpellEmote()
        {
            string[] ids = { "EmotiveVoldermort1", "EmotiveVoldermort3", "EmotiveVoldermort4", "EmotiveVoldermort5", "EmotiveVoldermort7", "EmotiveVoldermort9" };
            ObjRef snd = iCastingASpellEmote >= 0 && iCastingASpellEmote < ids.Length ? Emote(ids[iCastingASpellEmote]) : default;
            PlaySound(snd, Hp1Slot.Misc, null, false, 100000f);
            if (++iCastingASpellEmote > 5) iCastingASpellEmote = 0;
        }

        /// <summary>Hub5.BossQuirrel.PlayHurtHarryEmote: the next of nine gloats (radius 100000); remembers the time.</summary>
        public virtual void PlayHurtHarryEmote()
        {
            TimeOfLastSpeech = Level.TimeSeconds;
            TimeOfLastHarryHurt = Level.TimeSeconds;
            string[] ids = { "EmotiveVoldermort10", "EmotiveVoldermort35", "EmotiveVoldermort19", "EmotiveVoldermort36", "EmotiveVoldermort20", "EmotiveVoldermort21", "EmotiveVoldermort37", "EmotiveVoldermort22", "EmotiveVoldermort38" };
            ObjRef snd = iHurtHarryEmote >= 0 && iHurtHarryEmote < ids.Length ? Emote(ids[iHurtHarryEmote]) : default;
            PlaySound(snd, Hp1Slot.Misc, null, false, 100000f);
            if (++iHurtHarryEmote > 8) iHurtHarryEmote = 0;
        }

        /// <summary>Hub5.BossQuirrel.PlayGetsHurtSfx: the next of 16 slots (the even ones up to 8 are silent: commented-out troll sounds).</summary>
        public virtual void PlayGetsHurtSfx()
        {
            float PlaySpeed = 1.0f;
            ObjRef snd = default;
            switch (iGetsHurtSfx)
            {
                case 1: snd = Emote("EmotiveVoldermort2"); break;
                case 3: snd = Emote("EmotiveVoldermort6"); break;
                case 5: snd = Emote("EmotiveVoldermort8"); break;
                case 7: snd = Emote("EmotiveVoldermort11"); break;
                case 9: snd = Emote("EmotiveVoldermort12"); break;
                case 10: snd = Emote("EmotiveVoldermort13"); break;
                case 11: snd = Emote("EmotiveVoldermort14"); break;
                case 12: snd = Emote("EmotiveVoldermort15"); break;
                case 13: snd = Emote("EmotiveVoldermort16"); break;
                case 14: snd = Emote("EmotiveVoldermort17"); break;
                case 15: snd = Emote("EmotiveVoldermort18"); break;
            }
            PlaySound(snd, Hp1Slot.Misc, null, false, 100000f, PlaySpeed);
            if (++iGetsHurtSfx > 15) iGetsHurtSfx = 0;
        }

        /// <summary>Hub5.BossQuirrel.PlayGetsHurtSpeech: at most every 4 s, the next of three lines.</summary>
        public virtual void PlayGetsHurtSpeech()
        {
            if (Level.TimeSeconds - TimeOfLastSpeech < 4f) return;
            TimeOfLastSpeech = Level.TimeSeconds;
            string[] ids = { "147Voldemort5", "147Voldermort16", "147Voldermort21" };
            ObjRef snd = default; string str = "";
            if (iGetsHurtSpeech >= 0 && iGetsHurtSpeech < ids.Length) FindDialog(ids[iGetsHurtSpeech], ref snd, ref str);
            PlaySound(snd, Hp1Slot.Misc, null, false, 100000f);
            if (++iGetsHurtSpeech > 2) iGetsHurtSpeech = 0;
        }

        /// <summary>Hub5.BossQuirrel.PlayDieSpeech: 147Voldermort31.</summary>
        public virtual void PlayDieSpeech() => Say("147Voldermort31");

        void Burst(float? volume, float pitchLo, float pitchHi) =>
            PlaySound("HPSounds.Hub3_sfx.wind_violent_burst1", Hp1Slot.None, volume, false, 20000f, RandRange(pitchLo, pitchHi));

        void Fx(System.Type t) => Spawn(t);
        static readonly System.Type Circling = typeof(HP.Game.HP1.HPParticle.VoldEffectCircling);
        static readonly System.Type Lob = typeof(HP.Game.HP1.HPParticle.VoldEffectLob);

        // ------------------------------------------------------------------------------------------- states

        /// <summary>auto state Hub5.BossQuirrel.stateIdle.</summary>
        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub5.BossQuirrel.stateIdle code: breathe (tween 0.2), 600 s, again.</summary>
            public override int Code(Actor a, int pc)
            {
                a.LoopAnim("Breathe", 1f, 0.2f);
                a.Sleep(600f);
                return 0;
            }
        }

        /// <summary>state Hub5.BossQuirrel.stateRunToDestinationYaw.</summary>
        public partial class stateRunToDestinationYaw
        {
            /// <summary>
            /// Hub5.BossQuirrel.stateRunToDestinationYaw.Tick: global Tick; within 120 (2D) of Harry pause at once;
            /// otherwise advance the yaw round the mirror (truncated to whole units), on passing the destination stop there
            /// and pause 0.5/1/1.5 s (Rand(3)) — the move below still happens that tick — and MoveSmooth onto the circle.
            /// </summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (BossQuirrel)a;
                self.Global_Tick(dtime);
                if (VSize2D(LocationOf(self.QTarget) - self.Location) < 120f)
                {
                    self.PauseTime = 0f;
                    self.GotoState("statePause");
                    return;
                }
                float WalkYawAmount = self.GroundSpeed * self.GSToAngSpeed * dtime;
                if (self.bClockWiseMove) self.CurrentYaw = RotMath.AddF(self.CurrentYaw, WalkYawAmount);
                else self.CurrentYaw = RotMath.AddF(self.CurrentYaw, -WalkYawAmount);
                if ((((self.DestinationYaw - self.CurrentYaw) & 65535) < 32768) != self.bClockWiseMove)
                {
                    self.CurrentYaw = self.DestinationYaw;
                    self.LoopAnim("Breathe");
                    self.PauseTime = 0.5f + 0.5f * self.Rand(3);
                    self.GotoState("statePause");
                }
                var r = new Rotator(0, self.CurrentYaw, 0);
                Vector v = self.MirrorLoc + ToVector(r) * self.RunRadius;
                v.Z = self.Location.Z;
                self.MoveSmooth(v - self.Location);
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub5.BossQuirrel.stateRunToDestinationYaw code: the run direction, then the walk anim every 0.5 s.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossQuirrel)a;
                switch (pc)
                {
                    case 0:
                        self.bClockWiseMove = ((self.DestinationYaw - self.CurrentYaw) & 65535) < 32768;
                        goto case 1;
                    case 1:
                        self.UpdateWalkAnim();
                        self.Sleep(0.5f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.BossQuirrel.statePause.</summary>
        public partial class statePause
        {
            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub5.BossQuirrel.statePause code: breathe; every 0.1 s PauseTime runs down; at 0 the next action.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossQuirrel)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Breathe", 1f, 0.2f);
                        goto case 1;
                    case 1:
                        self.Sleep(0.1f);
                        return 2;
                    case 2:
                        self.PauseTime -= 0.1f;
                        if (self.PauseTime <= 0f)
                        {
                            int fv = self.FrameVersion;
                            self.DecideNextAction();
                            if (fv != self.FrameVersion) return Stop;
                        }
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.BossQuirrel.stateAttack.</summary>
        public partial class stateAttack
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.BossQuirrel.stateAttack code: breathe, a cast line at 20 %. Phase one, or phase two after a tracking
            /// shot: volleys (one in phase one: 3–5 shots by Rand(2) and lost health; two in phase two: 4–6 shots, the
            /// second opened by 'cast2', a wind burst and circling effect) of straight spells — 'cast' at 2 unless Harry is
            /// dead, an emote at 25 % from the second shot, the shot 0.4 s in (or sooner when the gap is short), the gap
            /// 1.1 s ×0.875 per shot down to 0.4 s; then a pause of 2 s (phase one) or 0.5 s. Otherwise one tracking spell
            /// and a 2 s pause.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossQuirrel)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Breathe", 1f, 0.2f);
                        if (self.FRand() < 0.2f) self.PlayCastASpellSpeech();
                        if (self.bBattlePhaseOne || (!self.bBattlePhaseOne && self.bLastShotWasTracking))
                        {
                            if (self.bLastShotWasTracking) self.bLastShotWasTracking = false;
                            self.VolleyCount = self.bBattlePhaseOne ? 1 : 2;
                            goto case 10;
                        }
                        self.bLastShotWasTracking = true;
                        self.Sleep(0.5f);
                        return 30;
                    case 10: // while (VolleyCount > 0)
                        if (self.VolleyCount <= 0)
                        {
                            self.PauseTime = self.bBattlePhaseOne ? 2.0f : 0.5f;
                            goto case 40;
                        }
                        if (self.bBattlePhaseOne)
                        {
                            self.NumShots = Trunc(3.0f + self.Rand(2) + (1.0f - self.GetHealth()) * 3.0f);
                            goto case 13;
                        }
                        self.NumShots = Trunc(3.0f + 1 + (1.0f - self.GetHealth()) * 3.0f);
                        if (self.VolleyCount == 1)
                        {
                            self.PlayAnim("cast2", 1f, 0.2f);
                            self.Sleep(0.5f);
                            return 11;
                        }
                        self.Sleep(1.0f);
                        return 13;
                    case 11:
                        self.Burst(null, 0.8f, 1.2f);
                        self.Fx(Circling);
                        self.FinishAnim();
                        return 13;
                    case 13:
                        self.PauseBetweenFiring = 1.1f;
                        self.NumRemainingShots = 0;
                        goto case 14;
                    case 14: // for (; NumRemainingShots < NumShots; )
                        if (self.NumRemainingShots >= self.NumShots)
                        {
                            self.VolleyCount--;
                            goto case 10;
                        }
                        self.PauseBetweenFiringTimer = self.PauseBetweenFiring;
                        if (!(self.QTarget?.HarryIsDead() ?? false)) self.PlayAnim("cast", 2.0f, 0.2f);
                        if (self.NumRemainingShots > 0 && self.FRand() < 0.25f) self.PlayCastingASpellEmote();
                        if (self.PauseBetweenFiringTimer < 0.8f)
                        {
                            self.Sleep(self.PauseBetweenFiringTimer - 0.4f);
                            self.PauseBetweenFiringTimer -= self.PauseBetweenFiringTimer - 0.4f;
                        }
                        else
                        {
                            self.Sleep(0.4f);
                            self.PauseBetweenFiringTimer -= 0.4f;
                        }
                        return 15;
                    case 15:
                        if (!(self.QTarget?.HarryIsDead() ?? false)) self.ShootStraightSpellAtHarry(false);
                        self.Sleep(self.PauseBetweenFiringTimer);
                        return 16;
                    case 16:
                        self.PauseBetweenFiring *= 0.875f;
                        if (self.PauseBetweenFiring < 0.4f) self.PauseBetweenFiring = 0.4f;
                        self.NumRemainingShots++;
                        goto case 14;
                    case 30: // tracking: for (NumRemainingShots = 1; > 0; --)
                        self.NumRemainingShots = 1;
                        goto case 31;
                    case 31:
                        if (self.NumRemainingShots <= 0)
                        {
                            self.PauseTime = 2.0f;
                            goto case 40;
                        }
                        self.Sleep(0.005f);
                        return 32;
                    case 32:
                        self.PlayAnim("cast", 1f, 0.1f);
                        self.Sleep(0.4f);
                        return 33;
                    case 33:
                        self.CastTrackingSpell();
                        self.NumRemainingShots--;
                        goto case 31;
                    case 40:
                        self.GotoState("statePause");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.BossQuirrel.stateTakeDamage (empty).</summary>
        public partial class stateTakeDamage { }

        /// <summary>state Hub5.BossQuirrel.stateHitByColumn.</summary>
        public partial class stateHitByColumn
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.BossQuirrel.stateHitByColumn code: −10 health; dead → the die line, stateDead; else 'hit', the hurt
            /// sound, 1.75 s, a hurt line at 50 %, the anim's end, 1 s, phase two at ≤ 40 health, the next action.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossQuirrel)a;
                switch (pc)
                {
                    case 0:
                        self.Health -= 10;
                        if (self.Health <= 0)
                        {
                            self.PlayDieSpeech();
                            self.GotoState("stateDead");
                            return Stop;
                        }
                        self.PlayAnim("hit");
                        self.PlayGetsHurtSfx();
                        self.Sleep(1.75f);
                        return 1;
                    case 1:
                        if (self.FRand() < 0.5f) self.PlayGetsHurtSpeech();
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.Sleep(1f);
                        return 3;
                    case 3:
                        {
                            int fv = self.FrameVersion;
                            if (self.bBattlePhaseOne && self.Health <= 40) self.StartBattlePhaseTwo();
                            self.DecideNextAction();
                            if (fv != self.FrameVersion) return Stop;
                            self.Sleep(0.005f);
                            return Stop;
                        }
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.BossQuirrel.stateHarryDead.</summary>
        public partial class stateHarryDead
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.BossQuirrel.stateHarryDead code: 'mad'; then forever: emote 37, 1.5 s, 'cast2', emote 35, four wind bursts
            /// (0.25 s apart, falling volume and pitch) with circling effects, the rest of emote 35, emote 36 and its length.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossQuirrel)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("mad", 1f, 0.2f);
                        goto case 1;
                    case 1:
                        self.TempSound = self.Emote("EmotiveVoldermort37");
                        self.TempSoundLen = self.GetSoundDuration(self.TempSound);
                        if (self.TempSoundLen == 0f) self.TempSoundLen = 1.0f;
                        self.PlaySound(self.TempSound);
                        self.Sleep(1.5f);
                        return 2;
                    case 2:
                        self.PlayAnim("cast2", 1f, 0.2f);
                        self.TempSound = self.Emote("EmotiveVoldermort35");
                        self.TempSoundLen = self.GetSoundDuration(self.TempSound);
                        if (self.TempSoundLen == 0f) self.TempSoundLen = 1.0f;
                        self.PlaySound(self.TempSound, Hp1Slot.None);
                        self.Burst(1.0f, 0.9f, 1.1f);
                        self.Fx(Circling);
                        self.Sleep(0.25f);
                        return 3;
                    case 3:
                        self.TempSoundLen -= 0.25f;
                        self.Burst(0.7f, 0.8f, 1.0f);
                        self.Fx(Circling);
                        self.Sleep(0.25f);
                        return 4;
                    case 4:
                        self.TempSoundLen -= 0.25f;
                        self.Burst(0.4f, 0.7f, 0.9f);
                        self.Fx(Circling);
                        self.Sleep(0.25f);
                        return 5;
                    case 5:
                        self.TempSoundLen -= 0.25f;
                        self.Burst(0.4f, 0.6f, 0.8f);
                        self.Fx(Circling);
                        self.Sleep(System.Math.Max(0f, self.TempSoundLen));
                        return 6;
                    case 6:
                        self.TempSound = self.Emote("EmotiveVoldermort36");
                        self.TempSoundLen = self.GetSoundDuration(self.TempSound);
                        if (self.TempSoundLen == 0f) self.TempSoundLen = 1.0f;
                        self.PlaySound(self.TempSound);
                        self.Sleep(self.TempSoundLen + 0.25f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.BossQuirrel.stateDead.</summary>
        public partial class stateDead
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            // The death sequence as data: each step = sounds/effects, then a sleep (0 = none). Kinds: B = wind burst,
            // T = troll_smasher, R = rock_breaking, F = fireplace_flare, V = voldemart_fire2 (all SLOT_None, radius 20000,
            // pitch RandRange(0.8, 1.2)); C = VoldEffectCircling, L = VoldEffectLob, D = SendDefeatedTrigger, Nn = n fire balls.
            static readonly (string Ops, float Sleep)[] Steps =
            {
                ("C B L", 0.5f), ("L", 0.5f),
                ("T C F L", 0.5f), ("L", 0.5f),
                ("D N1 C B L", 0.5f), ("L", 0.5f),
                ("N2 C T L", 0.5f), ("L", 0.5f),
                ("N3 C C B L", 0.5f), ("L", 0.5f),
                ("N3 T C C L", 0.5f), ("L", 0.5f),
                ("N4 C C R L", 0.5f), ("L", 0.5f),
                ("N4 C C C B L", 0.5f), ("L", 0.2f), ("L", 0.2f),
                ("T N3", 1f),
                ("N1 R L", 0.10f), ("L", 0.10f), ("L", 0.10f),
                ("L V N10 L", 0.10f), ("L", 0.10f), ("L", 0.10f), ("L", 0.10f), ("L", 2f),
            };

            /// <summary>
            /// Hub5.BossQuirrel.stateDead code: +60 Gryffindor points to Harry, 'die' at 0.25, then the sequence of wind
            /// bursts, smashes, circling and lobbed effects and fire balls (SendDefeatedTrigger after the first second — the
            /// GotoStoryBook cut scene, which captures him), then wait forever.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossQuirrel)a;
                if (pc == 0)
                {
                    (StoryEngine.FirstPlayerHarry(self) ?? self.PlayerHarry)?.Add60HousePointsToGryffindor();
                    self.PlayAnim("die", 0.25f);
                    pc = 100;
                }
                if (pc >= 100 && pc < 100 + Steps.Length)
                {
                    int s = pc - 100;
                    foreach (var op in Steps[s].Ops.Split(' '))
                    {
                        switch (op[0])
                        {
                            case 'C': self.Fx(Circling); break;
                            case 'L': self.Fx(Lob); break;
                            case 'B': self.Burst(null, 0.8f, 1.2f); break;
                            case 'T': self.PlaySound("HPSounds.Hub5_sfx.troll_smasher", Hp1Slot.None, null, false, 20000f, self.RandRange(0.8f, 1.2f)); break;
                            case 'R': self.PlaySound("HPSounds.Hub5_sfx.rock_breaking", Hp1Slot.None, null, false, 20000f, self.RandRange(0.8f, 1.2f)); break;
                            case 'F': self.PlaySound("HPSounds.Hub2_sfx.fireplace_flare", Hp1Slot.None, null, false, 20000f, self.RandRange(0.8f, 1.2f)); break;
                            case 'V': self.PlaySound("HPSounds.Hub5_sfx.voldemart_fire2", Hp1Slot.None, null, false, 20000f, self.RandRange(0.8f, 1.2f)); break;
                            case 'N': self.SpawnVoldFireBalls(int.Parse(op.Substring(1)), false); break;
                            case 'D':
                                {
                                    int fv = self.FrameVersion;
                                    self.SendDefeatedTrigger();
                                    if (fv != self.FrameVersion) return Stop;   // the cut scene captured him
                                    break;
                                }
                        }
                    }
                    self.Sleep(Steps[s].Sleep);
                    return pc + 1;
                }
                // Loop: forever.
                self.Sleep(1f);
                return 100 + Steps.Length;
            }
        }
    }

    /// <summary>
    /// Hand port of Hub5.Mirror (work/hp1/src/Hub5/Mirror.uc), the Mirror of Erised (a mover): Voldemort's straight
    /// spells bounce off its face (and may then hit him); other spells (Harry's Flipendo) turn it toward Quirrell,
    /// accelerating then decelerating over 2·sqrt(distance / 2 / rotateAccelaration) seconds.
    /// </summary>
    public partial class Mirror
    {
        /// <summary>Hub5.Mirror.PostBeginPlay (no Super): the first baseHarry; the closest BossQuirrel.</summary>
        public override void Global_PostBeginPlay()
        {
            PlayerHarry = null;
            foreach (var h in AllActors<baseHarry>()) { PlayerHarry = h; break; }
            float cd = 100000000f;
            foreach (var a in AllActors<BossQuirrel>())
            {
                float d = VSize(a.Location - Location);
                if (d < cd)
                {
                    cd = d;
                    boss = a;
                }
            }
        }

        /// <summary>Hub5.Mirror.SetYaw: the rotation with this yaw.</summary>
        public virtual void SetYaw(int Yaw)
        {
            Rotator r = Rotation;
            r.Yaw = Yaw;
            SetRotation(r);
        }

        /// <summary>Hub5.Mirror.modulus: into 0..range (by repeated addition/subtraction; range itself stays).</summary>
        public virtual int modulus(int Value, int range)
        {
            while (Value < 0) Value += range;
            while (Value > range) Value -= range;
            return Value;
        }

        /// <summary>
        /// Hub5.Mirror.TakeSpellEffect: a straight Voldemort spell flying against the mirror's face (its facing vector) is
        /// mirrored (no acceleration, turned along the new velocity, no target) and loses its instigator either way (so it
        /// can hit him) — false; a tracking spell — false; rotating — true; otherwise turn toward the boss — true.
        /// </summary>
        public virtual bool TakeSpellEffect(baseSpell spell)
        {
            if (spell is spellVoldemortStraight)
            {
                Vector HitNormal = ToVector(Rotation);
                if (Dot(spell.Velocity, HitNormal) < 0f)
                {
                    spell.Velocity = MirrorVectorByNormal(spell.Velocity, HitNormal);
                    spell.Acceleration = Vector.Zero;
                    spell.SetRotation(ToRotator(spell.Velocity));
                    spell.Target = null;
                }
                spell.Instigator = null;
                return false;
            }
            if (spell is spellVoldemortTracking) return false;
            if (IsInState("Rotating")) return true;
            Rotator spellHitDirection = ToRotator(LocationOf(boss) - Location);
            startDirection = modulus(Rotation.Yaw, 65536);
            targetDirection = modulus(spellHitDirection.Yaw, 65536);
            GotoState("Rotating");
            return true;
        }

        /// <summary>state Hub5.Mirror.Stationary.</summary>
        public partial class Stationary
        {
            /// <summary>Hub5.Mirror.Stationary.BeginState: empty.</summary>
            public override void BeginState(Actor a) { }
        }

        /// <summary>state Hub5.Mirror.Rotating.</summary>
        public partial class Rotating
        {
            /// <summary>
            /// Hub5.Mirror.Rotating.Tick: time on; past 2·switchTime set the target yaw and stop (Stationary) — the rest still
            /// runs this tick; the yaw = start + a·t² (accelerating) before switchTime, target − a·(2·switch − t)² after.
            /// </summary>
            public override void Tick(Actor a, float deltaTime)
            {
                var self = (Mirror)a;
                self.rotateTime += deltaTime;
                if (self.rotateTime >= self.switchTime * 2f)
                {
                    self.SetYaw(self.targetDirection);
                    self.GotoState("Stationary");
                }
                float tmpTime = self.rotateTime < self.switchTime ? self.rotateTime : (self.switchTime * 2f) - self.rotateTime;
                float yy = tmpTime * tmpTime * self.rotateAccelaration;
                if (self.rotateTime < self.switchTime)
                {
                    yy += self.startDirection;
                    if (yy > 65536f) yy -= 65536f;
                }
                else
                {
                    yy = self.targetDirection - yy;
                    if (yy < 0f) yy += 65536f;
                }
                self.SetYaw(UMath.Ftol(yy));
            }

            /// <summary>
            /// Hub5.Mirror.Rotating.BeginState: the rotate sound; the distance (clockwise, 0..65535); time 0; switchTime =
            /// sqrt(distance / accel / 2).
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (Mirror)a;
                self.PlaySound("HPSounds.Hub5_sfx.mirror_rotate", Hp1Slot.Misc, null, false, null, self.RandRange(0.925f, 1.075f));
                self.rotDistance = self.targetDirection - self.startDirection;
                if (self.rotDistance < 0) self.rotDistance += 65536;
                self.rotateTime = 0f;
                self.switchTime = self.rotDistance;
                self.switchTime /= self.rotateAccelaration;
                self.switchTime /= 2f;
                self.switchTime = (float)System.Math.Sqrt(self.switchTime);
            }
        }
    }

    /// <summary>
    /// Hand port of Hub5.MirrorInnerBoxObj (work/hp1/src/Hub5/MirrorInnerBoxObj.uc): the invisible spell target inside the
    /// mirror; it turns with the mirror and hands spells (and touching straight spells) to it. It does not destroy spells
    /// (bDoesntDestroySpell), so reflected spells fly on.
    /// </summary>
    public partial class MirrorInnerBoxObj
    {
        /// <summary>Hub5.MirrorInnerBoxObj.Tick: the mirror's rotation.</summary>
        public override void Global_Tick(float dtime)
        {
            if (_Mirror != null) SetRotation(_Mirror.Rotation);
        }

        /// <summary>Hub5.MirrorInnerBoxObj.PostBeginPlay (no Super): the first Mirror.</summary>
        public override void Global_PostBeginPlay()
        {
            _Mirror = null;
            foreach (var m in AllActors<Mirror>()) { _Mirror = m; break; }
        }

        /// <summary>Hub5.MirrorInnerBoxObj.TakeSpellEffect: the mirror's.</summary>
        public override bool Global_TakeSpellEffect(baseSpell Spell) => _Mirror != null && _Mirror.TakeSpellEffect(Spell);

        /// <summary>Hub5.MirrorInnerBoxObj.Touch: a straight Voldemort spell → TakeSpellEffect.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (Other is spellVoldemortStraight s) TakeSpellEffect(s);
        }
    }

    /// <summary>
    /// Hand port of Hub5.Column (work/hp1/src/Hub5/Column.uc) and Hub5.Hub5Column: the pillars of the mirror room. Hit by
    /// Voldemort's straight spell a column wobbles (1.25 s, 'teeter'); Flipendo on a wobbling column topples it ('fall');
    /// 0.4/fFallAnimRate s later, when Quirrell is within 250 and 15° of its fall, it breaks on him (HandleHitByColumn).
    /// Disintegrating, it bursts into _NumShards shards with smoke; Hub5Column then tells the boss (TriggerSpecial 0).
    /// Sound names follow the shipped Hub5.u imports.
    /// </summary>
    public partial class Column
    {
        /// <summary>Hub5.Column.Trigger (event): disintegrate upward from one radius above the bottom.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            Vector v = Location;
            v.Z += -CollisionHeight + CollisionRadius;
            Disintegrate(v, ToRotator(new Vector(0f, 0f, 1f)));
        }

        /// <summary>
        /// Hub5.Column.Disintegrate: shards along the column (gap = height·2/_NumShards, turned by dirn), each with a
        /// random rotation and a smoke puff; the first one gets the breaking-sound timer (RandRange(0.75, 1.3333)
        /// truncated: 0 or 1 s); then DestroyColumn.
        /// </summary>
        public virtual void Disintegrate(Vector start_locn, Rotator dirn)
        {
            Vector vectGap = default;
            vectGap.Z = CollisionHeight * 2f / _NumShards;
            vectGap = Rot(vectGap, dirn);
            start_locn += vectGap / 2f;
            for (int i = 0; i < _NumShards; ++i)
            {
                var a = (ColumnShard)Spawn(typeof(ColumnShard), null, default, start_locn, RotRand());
                if (i == 0)
                {
                    int t = UMath.Ftol(RandRange(0.75f, 1.3333f));
                    if (a != null) a.PlaySoundTimer = t;
                }
                Spawn(typeof(HP.Game.HP1.HPParticle.SmokeExplo_01), null, default, start_locn, new Rotator(0, 0, 0));
                start_locn += vectGap;
            }
            DestroyColumn();
        }

        /// <summary>Hub5.Column.DestroyColumn: the explode sound (radius 100000, pitch 0.9–1.1), destroyed.</summary>
        public virtual void DestroyColumn()
        {
            float pitch = RandRange(0.9f, 1.1f);
            PlaySound("HPSounds.Hub5_sfx.voldemorts_pillars_explode", Hp1Slot.Misc, null, false, 100000f, pitch);
            Destroy();
        }

        static bool IsVoldSpell(baseSpell s) => s is spellVoldemortStraight || s is spellVoldemortTracking;

        /// <summary>auto state Hub5.Column.Stationary.</summary>
        public partial class Stationary
        {
            /// <summary>
            /// Hub5.Column.Stationary.TakeSpellEffect: a straight Voldemort spell — Harry's first-wobble line, wobble
            /// (false: no return value).
            /// </summary>
            public override bool TakeSpellEffect(baseProps self, baseSpell Spell)
            {
                if (Spell is spellVoldemortStraight)
                {
                    (self.PlayerHarry as Harry)?.VoldColumnGotWobbled();
                    self.GotoState("Wobbling");
                }
                return false;
            }
        }

        /// <summary>state Hub5.Column.Wobbling.</summary>
        public partial class Wobbling
        {
            /// <summary>Hub5.Column.Wobbling.beginState: one of six thumps (Rand(6)), 'teeter' at 0.5.</summary>
            public override void BeginState(Actor a)
            {
                a.PlaySound("HPSounds.Hub5_sfx.Vold_Pillar_Thump_0" + (a.Rand(6) + 1));
                a.PlayAnim("teeter", 0.5f);
            }

            /// <summary>Hub5.Column.Wobbling.TakeSpellEffect: Voldemort's spells nothing; any other topples it (no spell any more).</summary>
            public override bool TakeSpellEffect(baseProps self, baseSpell Spell)
            {
                if (!IsVoldSpell(Spell))
                {
                    self.eVulnerableToSpell = ESpellType.SPELL_None;
                    self.GotoState("isFalling");
                }
                return false;
            }

            /// <summary>Hub5.Column.Wobbling.Tick: when the anim stops, stationary again.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                if (!a.IsAnimating()) a.GotoState("Stationary");
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub5.Column.Wobbling code: 1.25 s.</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0) a.Sleep(1.25f);
                return Stop;
            }
        }

        /// <summary>state Hub5.Column.isFalling.</summary>
        public partial class isFalling
        {
            /// <summary>Hub5.Column.isFalling.beginState: 'fall' (tween 1), the hit check timer at 0.4/fFallAnimRate, the puff sound.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Column)a;
                self.PlayAnim("fall", self.fFallAnimRate, 1f);
                self.SetTimer(0.4f / self.fFallAnimRate, false);
                float pitch = self.RandRange(0.9f, 1.1f);
                self.PlaySound("HPSounds.critters2_sfx.Norbert_puff", Hp1Slot.Misc, null, false, 100000f, pitch);
            }

            /// <summary>
            /// Hub5.Column.isFalling.Timer: with a BossQuirrel within 250 and 15° of the fall direction (yaw + 16384: the
            /// mesh falls along Y) the column breaks at once (AnimEnd) and Quirrell is hit.
            /// </summary>
            public override void Timer(Actor a)
            {
                var self = (Column)a;
                BossQuirrel q = null;
                foreach (var x in self.AllActors<BossQuirrel>()) { q = x; break; }
                if (q == null) return;
                Rotator r = self.Rotation;
                r.Yaw += 16384;
                Vector v = ToVector(r);
                Vector v2 = q.Location - self.Location;
                v2.Z = 0f;
                if (VSize(v2) < 250f && Dot(Normal(v2), v) > 0.966f)
                {
                    self.AnimEnd();
                    q.HandleHitByColumn();
                }
            }

            /// <summary>Hub5.Column.isFalling.AnimEnd: disintegrate along the fallen column from its base.</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (Column)a;
                Rotator fall = self.Rotation;
                fall.Pitch += 16384;
                fall.Yaw -= 16384;
                Vector start = self.Location;
                start.Z -= self.CollisionHeight;
                start.Z += self.CollisionRadius;
                Vector baseRadius = default;
                baseRadius.Z = self.CollisionRadius;
                baseRadius = Rot(baseRadius, fall);
                start += baseRadius;
                self.Disintegrate(start, fall);
            }
        }
    }

    public partial class Hub5Column
    {
        /// <summary>Hub5.Hub5Column.DestroyColumn: every BossQuirrel learns a column is gone (TriggerSpecial 0), then Column's.</summary>
        public override void DestroyColumn()
        {
            foreach (var a in new List<BossQuirrel>(AllActors<BossQuirrel>())) a.TriggerSpecial(this, 0);
            base.DestroyColumn();
        }
    }

    /// <summary>
    /// Hand port of Hub5.ColumnShard (work/hp1/src/Hub5/ColumnShard.uc): a falling, spinning, bouncing piece of a
    /// column or gargoyle (one of four meshes, scaled 0.5–3), gone after one or two wall bounces.
    /// </summary>
    public partial class ColumnShard
    {
        /// <summary>auto state Hub5.ColumnShard.isFalling.</summary>
        public partial class isFalling
        {
            /// <summary>
            /// Hub5.ColumnShard.isFalling.beginState: a mesh (int(4·FRand)), scale ×(0.5 + 2.5·FRand), spin = RotRand/4,
            /// velocity along another RotRand at velocityMult×1.25 (truncated), plus 2× upward, 1–2 bounces.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (ColumnShard)a;
                int randMesh = UMath.Ftol(4f * self.FRand());
                self.Mesh = "HProps.voldchallengepillarBit1Mesh";
                if (randMesh == 1) self.Mesh = "HProps.voldchallengepillarBit2Mesh";
                if (randMesh == 2) self.Mesh = "HProps.voldchallengepillarBit3Mesh";
                if (randMesh == 3) self.Mesh = "HProps.voldchallengepillarBit4Mesh";
                self.DrawScale *= 0.5f + (3.0f - 0.5f) * self.FRand();
                self.RandSpin = RotMath.Div(self.RotRand(), 4f);
                Rotator randRotVelocity = self.RotRand();
                self.velocityMult = UMath.Ftol(self.velocityMult * 1.25f);
                self.Velocity = ToVector(randRotVelocity) * self.velocityMult;
                self.Velocity.Z += 2.0f * self.velocityMult;
                self.NumBounces = 1 + self.Rand(2);
            }

            /// <summary>Hub5.ColumnShard.isFalling.Tick: spin (randSpin·dt·3) and fall (1000 uu/s²).</summary>
            public override void Tick(Actor a, float deltaTime)
            {
                var self = (ColumnShard)a;
                self.SetRotation(RotMath.Add(self.Rotation, RotMath.Mul(RotMath.Mul(self.RandSpin, deltaTime), 3f)));
                self.Velocity.Z -= deltaTime * 1000f;
            }

            /// <summary>Hub5.ColumnShard.isFalling.Timer: a breaking or smashing sound (FRand), volume 0.75, radius 100000.</summary>
            public override void Timer(Actor a)
            {
                ObjRef s = a.FRand() > 0.5f ? (ObjRef)"HPSounds.Hub5_sfx.rock_breaking" : (ObjRef)"HPSounds.Hub5_sfx.troll_smasher";
                float pitch = a.RandRange(0.9f, 1.1f);
                a.PlaySound(s, Hp1Slot.None, 0.75f, false, 100000f, pitch);
            }

            /// <summary>
            /// Hub5.ColumnShard.isFalling.HitWall: damp the vertical speed (0.2–0.5), mirror off the wall, smoke at
            /// Rand(1000) &gt; 500; no bounces left → destroyed; one bounce less.
            /// </summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (ColumnShard)a;
                self.Velocity.Z *= 0.20f + self.FRand() * 0.3f;
                self.Velocity = MirrorVectorByNormal(self.Velocity, HitNormal);
                if (self.Rand(1000) > 500) self.Spawn(typeof(HP.Game.HP1.HPParticle.SmokeExplo_01), null, default, self.Location, new Rotator(0, 0, 0));
                if (self.NumBounces == 0) self.Destroy();
                self.NumBounces--;
            }

            /// <summary>Hub5.ColumnShard.isFalling.Landed: mirror the velocity off the floor.</summary>
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (ColumnShard)a;
                self.Velocity = MirrorVectorByNormal(self.Velocity, HitNormal);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub5.ColumnShard.isFalling code: the breaking sound timer when set.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ColumnShard)a;
                if (pc == 0 && self.PlaySoundTimer > 0) self.SetTimer(self.PlaySoundTimer, false);
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Hub5.Hub5Gargoyle (work/hp1/src/Hub5/Hub5Gargoyle.uc): the gargoyles of the mirror room break in three
    /// steps when Voldemort's spells hit them (shards and smoke, the broken meshes, then gone).
    /// </summary>
    public partial class Hub5Gargoyle
    {
        /// <summary>Hub5.Hub5Gargoyle.Trigger: nothing.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) { }

        /// <summary>
        /// Hub5.Hub5Gargoyle.Disintegrate: NumShards shards with smoke along the height; the egg-hatching crack at 50 %
        /// (volume 0.6), then rock breaking or troll smash (FRand).
        /// </summary>
        public virtual void Disintegrate(Vector start_locn, Rotator dirn)
        {
            Vector vectGap = default;
            vectGap.Z = CollisionHeight * 2f / NumShards;
            vectGap = Rot(vectGap, dirn);
            start_locn += vectGap / 2f;
            for (int i = 0; i < NumShards; ++i)
            {
                Spawn(typeof(ColumnShard), null, default, start_locn, RotRand());
                Spawn(typeof(HP.Game.HP1.HPParticle.SmokeExplo_01), null, default, start_locn, new Rotator(0, 0, 0));
                start_locn += vectGap;
            }
            if (FRand() < 0.5f)
            {
                float p = RandRange(0.9f, 1.1f);
                PlaySound("HPSounds.critters2_sfx.Norbert_egg_hatching", Hp1Slot.None, 0.6f, false, 100000f, p);
            }
            ObjRef s = FRand() > 0.5f ? (ObjRef)"HPSounds.Hub5_sfx.rock_breaking" : (ObjRef)"HPSounds.Hub5_sfx.troll_smasher";
            float pitch = RandRange(0.9f, 1.1f);
            PlaySound(s, Hp1Slot.None, null, false, 100000f, pitch);
        }

        /// <summary>
        /// Hub5.Hub5Gargoyle.TakeSpellEffect: a Voldemort spell (straight or tracking) breaks it a step: shards upward from
        /// its location, then the second broken mesh, the third, then destroyed (false: no return value).
        /// </summary>
        public override bool Global_TakeSpellEffect(baseSpell Spell)
        {
            if (Spell is spellVoldemortStraight || Spell is spellVoldemortTracking)
            {
                Disintegrate(Location, ToRotator(new Vector(0f, 0f, 1f)));
                CurrentLife++;
                switch (CurrentLife)
                {
                    case 1: Mesh = "HProps.voldChallengeBrokeGargoyle2Mesh"; break;
                    case 2: Mesh = "HProps.voldChallengeBrokeGargoyle3Mesh"; break;
                    case 3: Destroy(); break;
                }
            }
            return false;
        }
    }
}

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.spellVoldemortStraight: Voldemort's straight spell (575 uu/s); touching a Harry hurts him by
    /// Damage (10) after the projectile touch.
    /// </summary>
    public partial class spellVoldemortStraight
    {
        /// <summary>HPBase.spellVoldemortStraight.Touch: the projectile touch, then a touched Harry takes Damage.</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (Other is baseHarry h) h.TakeDamage(UMath.Ftol(Damage), null, Vector.Zero, Vector.Zero, Name.None);
        }
    }

    /// <summary>
    /// Hand port of HPBase.spellVoldemortTracking: Voldemort's homing spell (250 uu/s, 15 damage): it turns toward Harry
    /// (6× the angle difference per second), and after 3 s it bursts (HurtRadius) and is gone.
    /// Co-op (M4.5 §0.4): it homes on the player Harry nearest to it when cast.
    /// </summary>
    public partial class spellVoldemortTracking
    {
        /// <summary>
        /// HPBase.spellVoldemortTracking.PostBeginPlay: baseSpell's, 'all' at 2, a 3 s life timer, the first player Harry.
        /// Not the original (co-op): the nearest player Harry.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("all", 2.0f, 0.0f);
            SetTimer(3.0f, false);
            PlayerHarry = CoopTargets.Nearest(this) ?? StoryEngine.FirstPlayerHarry(this);
        }

        /// <summary>HPBase.spellVoldemortTracking.Touch: the projectile touch, then a touched Harry takes Damage.</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (Other is baseHarry h) h.TakeDamage(UMath.Ftol(Damage), null, Vector.Zero, Vector.Zero, Name.None);
        }

        /// <summary>HPBase.spellVoldemortTracking.Destroyed: Super.</summary>
        public override void Global_Destroyed() => base.Global_Destroyed();

        /// <summary>
        /// HPBase.spellVoldemortTracking.Timer: MiscSound (volume 3·DrawScale), a damage-triggered mover base takes the
        /// damage, HurtRadius (radius min(250, 75·DrawScale)), destroyed.
        /// </summary>
        public override void Global_Timer()
        {
            PlaySound(MiscSound, Hp1Slot.Misc, 3.0f * DrawScale);
            if (Base is Mover m && m.bDamageTriggered)
                Base.TakeDamage(UMath.Ftol(Damage), Instigator, Location, MomentumTransfer * Normal(Velocity), MyDamageType);
            HurtRadius(Damage, System.Math.Min(250f, DrawScale * 75f), MyDamageType, MomentumTransfer * DrawScale, Location);
            Destroy();
        }

        /// <summary>HPBase.spellVoldemortTracking.Tick: turn toward Harry (Normalize(diff)·dt·6), fly along the facing at Speed, then baseSpell's Tick.</summary>
        public override void Global_Tick(float fDeltaTime)
        {
            Rotator NewRotation = ToRotator(LocationOf(PlayerHarry) - Location);
            SetRotation(HP.Game.HP1.Hub5.RotMath.Add(Rotation,
                HP.Game.HP1.Hub5.RotMath.Mul(HP.Game.HP1.Hub5.RotMath.Mul(HP.Game.HP1.Hub5.RotMath.Normalize(new Rotator(NewRotation.Pitch - Rotation.Pitch, NewRotation.Yaw - Rotation.Yaw, NewRotation.Roll - Rotation.Roll)), fDeltaTime), 6f)));
            Velocity = Speed * ToVector(Rotation);
            base.Global_Tick(fDeltaTime);
        }
    }
}

namespace HP.Game.HP1.HPParticle
{
    /// <summary>Hand port of HPParticle.VoldEffectCircling: a particle cloud circling out and rising from where it was spawned.</summary>
    public partial class VoldEffectCircling
    {
        /// <summary>HPParticle.VoldEffectCircling.PostBeginPlay (no Super): start point, height ±20, start yaw, speed ×0.8–1.2, direction (Rand(2)).</summary>
        public override void Global_PostBeginPlay()
        {
            vStartLoc = Location;
            Z = Location.Z + FRand() * 40f - 20f;
            YawFromOwner = FRand() * 65536f;
            YawSpeed *= 0.8f + FRand() * 0.4f;
            if (Rand(2) == 0) YawSpeed = -YawSpeed;
        }

        /// <summary>HPParticle.VoldEffectCircling.Tick: yaw, radius and (accelerating) height grow; placed on the circle.</summary>
        public override void Global_Tick(float dtime)
        {
            YawFromOwner += YawSpeed * dtime;
            fRadius += fRadiusIncSpeed * dtime;
            zIncSpeed += 20f * dtime;
            Z += zIncSpeed * dtime;
            var r = new Rotator(0, UMath.Ftol(YawFromOwner), 0);
            SetLocation(vStartLoc + ToVector(r) * fRadius + new Vector(0f, 0f, Z));
        }
    }

    /// <summary>Hand port of HPParticle.VoldEffectLob: a particle cloud thrown up in a random direction under gravity.</summary>
    public partial class VoldEffectLob
    {
        /// <summary>HPParticle.VoldEffectLob.PostBeginPlay (no Super): random yaw, pitch 6000–12000, fFlySpeed.</summary>
        public override void Global_PostBeginPlay()
        {
            Rotator r = default;
            r.Yaw = UMath.Ftol(FRand() * 65536f);
            r.Pitch = UMath.Ftol(9000.0f + FRand() * 6000f - 3000.0f);
            Velocity = ToVector(r) * fFlySpeed;
        }

        /// <summary>HPParticle.VoldEffectLob.Tick: gravity (fGravityEffect), moved by its velocity.</summary>
        public override void Global_Tick(float dtime)
        {
            Velocity.Z += -fGravityEffect * dtime;
            SetLocation(Location + Velocity * dtime);
        }
    }

    /// <summary>Hand port of HPParticle.VoldBigFireBall: a fire ball moved by the velocity Voldemort gave it.</summary>
    public partial class VoldBigFireBall
    {
        /// <summary>HPParticle.VoldBigFireBall.Tick.</summary>
        public override void Global_Tick(float dtime) => SetLocation(Location + Velocity * dtime);
    }
}

namespace HP.Game.HP1.HarryPotter
{
    public partial class Harry
    {
        /// <summary>HarryPotter.Harry.VoldColumnGotWobbled: the first time, Harry's line harry_159 (SLOT_None).</summary>
        public virtual void VoldColumnGotWobbled()
        {
            if (!bPlayedFirstColumnWobbleSpeech)
            {
                bPlayedFirstColumnWobbleSpeech = true;
                ObjRef snd = default; string str = "";
                theNarrator?.FindDialog("harry_159", ref snd, ref str);
                PlaySound(snd, Hp1Slot.None);
            }
        }
    }
}

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.TriggerShakeCamera (work/hp1/src/HPBase/TriggerShakeCamera.uc): triggered or touched it shakes
    /// Harry's view (ShakeTime, RollMag, vertmag). Not the original (co-op): every player Harry's view.
    /// </summary>
    public partial class TriggerShakeCamera
    {
        /// <summary>HPBase.TriggerShakeCamera.PostBeginPlay (no Super): the first baseHarry.</summary>
        public override void Global_PostBeginPlay()
        {
            PlayerHarry = null;
            foreach (var h in AllActors<baseHarry>()) { PlayerHarry = h; break; }
        }

        /// <summary>HPBase.TriggerShakeCamera.Trigger (event).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        /// <summary>HPBase.TriggerShakeCamera.Touch: Engine.Trigger's Touch, then the shake.</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            ProcessTrigger();
        }

        /// <summary>HPBase.TriggerShakeCamera.ProcessTrigger: ShakeView on Harry. Not the original (co-op): on every player Harry.</summary>
        public virtual void ProcessTrigger()
        {
            bool any = false;
            foreach (var h in CoopTargets.PlayerHarrys(this)) { any = true; h.ShakeView(ShakeTime, RollMag, vertmag); }
            if (!any) PlayerHarry?.ShakeView(ShakeTime, RollMag, vertmag);
        }
    }
}
