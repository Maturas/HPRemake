using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// Owner feedback L38 (H2.md third round, 2026-11-14): "Skurge challenge: Peeves plays his cut scene, then stays stuck in
// place". Ch2Skurge's Peeves is hgame.BossRailMove0 (Tag Peeves): CutScene11 ends with "trigger BossPeevesTrigger" →
// hgame.BossEncounterTrigger0 starts Harry's boss encounter and triggers Peeves, who then patrols his rail between the
// 'Malfeeves1' navigation points, throws ectoplasm (hgame.spellEcto) at Harry and takes Skurge hits (5 to beat; then
// TrigEventWhenDefeated PeevesBarsET2 → CutScene17, his exit). None of these classes was ported (scaffold stubs), so Peeves
// never left stateIdle. Ported here: hgame.baseBoss, hgame.BossRailMove, hgame.BossEncounterTrigger, hgame.spellEcto,
// hgame.EnemyHealthManager (the boss bar), harry.StartBossEncounter / StopBossEncounter / ProcessAccel's rail branch /
// UpdateRotationToTarget / KeepPawnInsidePlane and BaseCam.StateBossCam.

namespace HP.Game.HP2.hgame
{
    public partial class harry
    {
        /// <summary>
        /// hgame.harry.StartBossEncounter: lock onto the boss (strafe), fixed facing / reversed input / standing still as
        /// asked, the forced spell (no auto-select), the cursor's extended reach, the boss camera, the boss's health bar.
        /// </summary>
        public virtual void StartBossEncounter(baseBoss Boss, bool in_bHarryShouldLockOntoBoss, bool in_bReverseInput, bool in_bKeepHarryFixed, bool in_bCanCast, Vector in_vFixedFaceDirection, ESpellType ForceSpellType, bool in_bExtendedTargetting, bool in_bDontShowBossMeter)
        {
            BossTarget = Boss;
            bLockedOnTarget = in_bHarryShouldLockOntoBoss;
            if (in_vFixedFaceDirection.X != 0f || in_vFixedFaceDirection.Y != 0f || in_vFixedFaceDirection.Z != 0f)
            {
                bFixedFaceDirection = true;
                vFixedFaceDirection = Normal(in_vFixedFaceDirection);
            }
            bStrafe = (byte)(in_bHarryShouldLockOntoBoss ? 1 : 0);
            if (in_bReverseInput)
            {
                bReverseInput = true;
                bConstrainYaw = true;
            }
            if (in_bKeepHarryFixed) bKeepStationary = true;
            bCanCast = in_bCanCast;
            bTargettingError = false;
            if (ForceSpellType != ESpellType.SPELL_None && Weapon is baseWand w)
            {
                w.ChooseSpell(ForceSpellType, true);
                w.bAutoSelectSpell = false;
            }
            bExtendedTargetting = in_bExtendedTargetting;
            SpellCursor?.SetLOSDistance(bExtendedTargetting ? 1000f : 0f);
            if (in_bHarryShouldLockOntoBoss && Boss != null && !Boss.SetCamMode()) Cam?.SetCameraMode(BaseCam.ECamMode.CM_Boss);
            if (Boss != null)
            {
                Boss.StartBossEncounter();
                if (!in_bDontShowBossMeter)
                {
                    var EHealth = FancySpawn(typeof(EnemyHealthManager)) as EnemyHealthManager;
                    EHealth?.Start(Boss);
                }
                else
                {
                    Cam?.SetDistance(100f);
                    Cam?.SetZOffset(250f);
                    Cam?.SetXOffset(-50f);
                }
            }
        }

        /// <summary>hgame.harry.StopBossEncounter: everything back (auto-select, normal reach, run speed, standard camera).</summary>
        public virtual void StopBossEncounter()
        {
            BossTarget = null;
            bLockedOnTarget = false;
            bFixedFaceDirection = false;
            bStrafe = 0;
            bKeepStationary = false;
            bReverseInput = false;
            bConstrainYaw = false;
            if (Weapon is baseWand w)
            {
                w.ChooseSpell(ESpellType.SPELL_None);
                w.bAutoSelectSpell = true;
            }
            bCanCast = true;
            bCastFastSpells = false;
            bTargettingError = true;
            bExtendedTargetting = false;
            SpellCursor?.SetLOSDistance(0f);
            GroundRunSpeed = ((harry)DefaultOf(GetType())).GroundRunSpeed;
            GroundSpeed = GroundRunSpeed;
            Cam?.SetCameraMode(BaseCam.ECamMode.CM_Standard);
        }

        static readonly System.Collections.Generic.Dictionary<Type, Actor> _defaultsBoss = new System.Collections.Generic.Dictionary<Type, Actor>();
        static Actor DefaultOf(Type t)
        {
            lock (_defaultsBoss) { if (!_defaultsBoss.TryGetValue(t, out var d)) _defaultsBoss[t] = d = (Actor)Activator.CreateInstance(t); return d; }
        }

        /// <summary>hgame.harry.UpdateRotationToTarget: a fixed facing, or face the boss (its GetHarryFaceLocation).</summary>
        public virtual void UpdateRotationToTarget()
        {
            if (bFixedFaceDirection)
            {
                var R = vFixedFaceDirection.Rotation();
                R.Pitch = 0; R.Roll = 0;
                SetRotation(R);
                ViewRotation = R;
            }
            else if (BossTarget != null)
            {
                var TargetLoc = BossTarget is baseBoss b ? b.GetHarryFaceLocation() : BossTarget.Location;
                var R = (TargetLoc - Location).Rotation();
                R.Pitch = Rotation.Pitch;
                ViewRotation = R;
                DesiredRotation = R;
            }
        }

        /// <summary>hgame.harry.KeepPawnInsidePlane: past the plane, the push out of it replaces the inward part.</summary>
        public virtual Vector KeepPawnInsidePlane(Vector vAccel, Vector vPlanePoint, Vector vPlaneNormal)
        {
            float D = Vector.Dot(Location - vPlanePoint, vPlaneNormal);
            if (D > 0f)
            {
                var x2 = -vPlaneNormal;
                var y2 = Vector.Cross(new Vector(0f, 0f, 1f), x2);
                float xMag = Vector.Dot(vAccel, x2), yMag = Vector.Dot(vAccel, y2);
                if (xMag < 0f) xMag = D * 10f;
                vAccel = x2 * xMag + y2 * yMag;
            }
            return vAccel;
        }
    }

    /// <summary>Hand port of hgame.baseBoss (the boss base: hits counted against iNumHitsToBeat, defeat/victory events).</summary>
    public partial class baseBoss
    {
        /// <summary>hgame.baseBoss.PostBeginPlay: a fully blocking boss sets its collision again (KW v79: the flags as given).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (bCollideActors && bBlockActors && bBlockPlayers) SetCollision(true, true, true);
        }

        public virtual void StartBossEncounter() => Health = 100;
        public override float GetHealth() => 1.0f - (float)iNumHits / iNumHitsToBeat;
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        /// <summary>hgame.baseBoss.SendDefeatedTrigger (its ClientMessage dropped).</summary>
        public virtual void SendDefeatedTrigger() { if (!TrigEventWhenDefeated.IsNone) TriggerEvent(TrigEventWhenDefeated, this, this); }
        public virtual void SendVictoriousTrigger() { if (!TrigEventWhenVictor.IsNone) TriggerEvent(TrigEventWhenVictor, this, this); }
        public virtual void SendDefeatedTrigger2() { if (!TrigEventWhenDefeated2.IsNone) TriggerEvent(TrigEventWhenDefeated2, this, this); }
        public virtual void SendVictoriousTrigger2() { if (!TrigEventWhenVictor2.IsNone) TriggerEvent(TrigEventWhenVictor2, this, this); }

        public virtual Vector GetCamTargetLoc() => Location;
        public virtual Vector GetTargetLocation() => Location;
        public virtual Vector GetHarryFaceLocation() => Location;
        public virtual Vector GetHarryMovementCenter() => Location;

        /// <summary>hgame.baseBoss.HandleSpellFlipendo: GotoState('DoFlip') (the rail boss has no such state: UObject::GotoState leaves it state-less, as the original).</summary>
        public override bool Global_HandleSpellFlipendo(baseSpell spell, Vector vHitLocation)
        {
            GotoState("DoFlip");
            return false;
        }

        public virtual Rotator AdjustAim(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget) => Rotation;
        public virtual Vector GetCameraOffset() => Vector.Zero;
        public virtual Name GetCamState() => CamStateName;
        public virtual void TweakSetting(string S) { }
        public virtual void BeatBoss() { }
        public virtual bool SetCamMode() => false;
    }

    /// <summary>Hand port of hgame.BossRailMove (Ch2Skurge's Peeves: patrols a rail, throws ectoplasm, Skurge hurts him).
    /// Not the original (co-op, O2 round 3, Coop.cs): his facing, aim and ectoplasm follow <see cref="baseBoss.Victim"/>
    /// (PlayerHarry with one player); difficulty and the encounter's end stay player 1's.</summary>
    public partial class BossRailMove
    {
        /// <summary>
        /// hgame.BossRailMove.PostBeginPlay: the rail ends (the first two navigation points tagged NavPoint_MoveTagName), the
        /// point that sets Harry's distance (NavPoint_HarryDistanceTagName), the four corners v1..v4 / normals n1, n2 of
        /// Harry's area (ProcessAccel), the first move, the 0.2 s sound timer.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            vMoveDir = new Vector(1f, 0f, 0f);            MoveSpeed = GroundSpeed;
            foreach (var A in AllActors<NavigationPoint>(NavPoint_MoveTagName))
            {
                if (RailEnd1 == null) RailEnd1 = A;
                else { RailEnd2 = A; break; }
            }
            foreach (var A in AllActors<NavigationPoint>(NavPoint_HarryDistanceTagName)) { HarryDistNavPoint = A; break; }
            if (RailEnd1 != null && RailEnd2 != null && HarryDistNavPoint != null)
            {
                var v0 = Normal(RailEnd2.Location - RailEnd1.Location);
                var V = v0 * Vector.Dot(HarryDistNavPoint.Location - RailEnd1.Location, v0);
                vClosestPointOnRail = RailEnd1.Location + V;
                vNormalToHarryMoveRail = HarryDistNavPoint.Location - vClosestPointOnRail;
                DistToHarryMoveRail = vNormalToHarryMoveRail.Size();
                vNormalToHarryMoveRail = Normal(vNormalToHarryMoveRail);
                v1 = RailEnd1.Location + vNormalToHarryMoveRail * 120f;
                v2 = RailEnd2.Location + vNormalToHarryMoveRail * 120f;
                v3 = v1 + vNormalToHarryMoveRail * (DistToHarryMoveRail - 80f);
                v4 = v2 + vNormalToHarryMoveRail * (DistToHarryMoveRail - 80f);
                n1 = Normal(v1 - v3);
                n2 = Normal(v2 - v1);
            }
            FindNewMoveToLoc();
            SetTimer(0.2f, true);
        }

        /// <summary>hgame.BossRailMove.Timer: the hurt-Harry and quiet timers.</summary>
        public override void Global_Timer()
        {
            if (PlayHarryHurtTimer > 0f)
            {
                PlayHarryHurtTimer -= 0.2f;
                if (PlayHarryHurtTimer <= 0f)
                {
                    PlayHarryHurtTimer = 0f;
                    PlayMalfoyHitHarrySfx();
                    PlayNoSoundsTimer = 2.0f;
                }
            }
            if (PlayNoSoundsTimer > 0f)
            {
                PlayNoSoundsTimer -= 0.2f;
                if (PlayNoSoundsTimer < 0f) PlayNoSoundsTimer = 0f;
            }
        }

        public override float GetHealth() => (float)(iNumHitsToBeat - iNumHits) / iNumHitsToBeat;

        /// <summary>hgame.BossRailMove.Trigger: start patrolling, a laugh (its ClientMessage dropped).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            GotoState("PatrolForHarry");
            PlayDialogLoud("PC_PVS_happy01fx");
        }

        /// <summary>hgame.BossRailMove.AdjustAim: at Harry, pitched up 5°..45° by his distance (lobbed further when close).</summary>
        public override Rotator AdjustAim(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget)
        {
            var R = (Victim.Location - Location).Rotation();
            float degrees = Math.Clamp(VSize2D(Victim.Location - Location), 0f, DistToHarryMoveRail) / DistToHarryMoveRail;
            degrees = degrees * degrees * 40.0f + 5.0f;
            degrees = 90.0f - degrees;
            R.Pitch = (int)(degrees * 65536.0f / 360.0f);
            return R;
        }

        /// <summary>hgame.BossRailMove.HandleSpellSkurge: a hit (TakeDamage 5).</summary>
        public override bool HandleSpellSkurge(baseSpell spell, Vector vHitLocation)
        {
            TakeDamage(5, null, Vector.Zero, Vector.Zero, Name.None);
            return true;
        }

        public virtual bool Global_FlyBackToVPosSave() => false;
        public virtual bool Global_RespondToDamage() => true;

        /// <summary>
        /// hgame.BossRailMove.TakeDamage: an ouch; a hit counted; the last one sends TrigEventWhenDefeated, ends Harry's
        /// encounter, removes his ectoplasm and shows the ecto behind him, idle; else the hit loop (stateHit3).
        /// </summary>
        public override void Global_TakeDamage(int Damage, Pawn InstigatedBy, Vector HitLocation, Vector Momentum, Name DamageType)
        {
            bFlyBackToVPosSave = FlyBackToVPosSave();
            PlayOuchSfx(false);
            iNumHits++;
            if (iNumHits >= iNumHitsToBeat)
            {
                if (iNumHits == iNumHitsToBeat)
                {
                    SendDefeatedTrigger();
                    PlayerHarry.StopBossEncounter();
                    CleanupAfterBoss();
                    SetPhysics(EPhysics.PHYS_Flying);
                    GroundSpeed = 300f;
                    GotoState("stateIdle");
                }
            }
            else if (RespondToDamage())
            {
                PlayAnim("prefly", 1.0f, 0.3f);
                GotoState(bFlyBackToVPosSave ? "stateHit2" : "stateHit3");
            }
        }

        public virtual void PlayRunAnim() => LoopAnim("Flying", 1.0f, 1.0f);

        /// <summary>hgame.BossRailMove.FindNewMoveToLoc: first the rail's middle, then a random rail point at least a fifth of it away.</summary>
        public virtual void FindNewMoveToLoc()
        {
            if (RailEnd1 == null || RailEnd2 == null)
                vMoveTo = Location + Normal(new Vector(FRand() * 2f - 1f, FRand() * 2f - 1f, FRand() * 2f - 1f));   // VRand (**uncertain**: the native's distribution)
            else
            {
                if (!bDidFirstMove)
                {
                    bDidFirstMove = true;
                    vMoveTo = (RailEnd2.Location + RailEnd1.Location) / 2f;
                }
                else
                {
                    float D = VSize2D(RailEnd2.Location - RailEnd1.Location);
                    for (int I = 0; I < 5; I++)
                    {
                        vMoveTo = RailEnd1.Location + (RailEnd2.Location - RailEnd1.Location) * FRand();
                        if (VSize2D(vMoveTo - Location) > D / 5f) break;
                    }
                }
                bMovingLeft = Vector.Dot(RailEnd2.Location - RailEnd1.Location, vMoveTo - Location) < 0f;
            }
            vMoveDir = Normal(vMoveTo - Location);
        }

        /// <summary>hgame.BossRailMove.ShootSpell: an ectoplasm ball at Harry (4× its particles, 0.35× its speed).</summary>
        public virtual void ShootSpell()
        {
            var R = Rotation;
            R.Yaw = (Victim.Location - Location).Rotation().Yaw;
            var A = SpawnSpellEx(typeof(spellEcto), Location, R, Victim) as spellEcto;
            if (A == null) return;   // Accessed None in the original
            if (A.fxFlyParticleEffect != null) A.fxFlyParticleEffect.ParticlesPerSec.Base *= 4f;
            A.Velocity *= 0.35f;
        }

        /// <summary>hgame.BossRailMove.PlayOuchSfx: peeves_ow01..03 in turn (the first skipped unless talking) and the long ouch.</summary>
        public virtual void PlayOuchSfx(bool bPlayTalkingOuches)
        {
            bDoTakeDamageSpeech = true;
            if (!bPlayTalkingOuches && iCurrentOuchSfx == 0) iCurrentOuchSfx++;
            string Str = iCurrentOuchSfx == 0 ? "peeves_ow01" : iCurrentOuchSfx == 1 ? "peeves_ow02" : iCurrentOuchSfx == 2 ? "peeves_ow03" : "";
            if (Str != "") PlayDialogLoud(Str);
            PlayDialogLoud("peeves_ow_long", default, 0f, false, 0f, RandRange(0.8f, 1.2f));
            iCurrentOuchSfx++;
            if (iCurrentOuchSfx > 2) iCurrentOuchSfx = 0;
        }

        /// <summary>hgame.BossRailMove.PlayHitSfx: plays a None sound in the shipped script (silent); the counters only.</summary>
        public virtual void PlayHitSfx()
        {
            if (PlayNoSoundsTimer != 0f || !bDoTakeDamageSpeech) return;
            iHitSfx++;
            if (iHitSfx > 2) iHitSfx = 0;
            PlayNoSoundsTimer = 3.0f;
        }

        /// <summary>hgame.BossRailMove.PlayRandomSfx: a None sound (silent); the counters.</summary>
        public virtual void PlayRandomSfx()
        {
            if (PlayNoSoundsTimer != 0f) return;
            if (FRand() < 0.75f) return;
            iRandomSfx++;
            if (iRandomSfx > 4) iRandomSfx = 0;
            PlayNoSoundsTimer = 3.0f;
        }

        /// <summary>hgame.BossRailMove.PlayMalfoyHitHarrySfx: a None sound (silent); the counter.</summary>
        public virtual void PlayMalfoyHitHarrySfx()
        {
            if (PlayNoSoundsTimer != 0f || PlayerHarry.HarryIsDead()) return;
            iMalfoyHitHarrySfx++;
            if (iMalfoyHitHarrySfx > 5) iMalfoyHitHarrySfx = 0;
        }

        public virtual void HarryWasHurt(bool bHarryWasKilled) { if (PlayHarryHurtTimer == 0f) PlayHarryHurtTimer = 1.0f; }

        /// <summary>hgame.BossRailMove.CleanupAfterBoss: his flying ectoplasm gone, the ecto behind him (EctoBehindPeeves) shown.</summary>
        public virtual void CleanupAfterBoss()
        {
            if (SpellToCast != null) foreach (var A in AllActors<Actor>()) if (SpellToCast.IsInstanceOfType(A)) A.Destroy();
            foreach (var A in AllActors<Actor>("EctoBehindPeeves")) A.GotoState("stateShowing");
        }

        /// <summary>state stateIdle (auto): not hurt; the start animation.</summary>
        public new partial class stateIdle
        {
            public override bool RespondToDamage(BossRailMove self) => false;
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                if (!self.StartAnim.IsNone) self.LoopAnim(self.StartAnim);
                return Stop;
            }
        }

        /// <summary>state PatrolForHarry: glide to vMoveTo along the rail facing Harry; there a short wait (¼ after a turn) or an attack.</summary>
        public partial class PatrolForHarry
        {
            public override void BeginState(Actor a) => ((BossRailMove)a).FindNewMoveToLoc();

            /// <summary>Harry touching him is pushed sideways along the rail.</summary>
            public override void Touch(Actor a, Actor Other)
            {
                var self = (BossRailMove)a;
                if (Other is harry h && self.RailEnd1 != null && self.RailEnd2 != null)
                    h.vAdditionalAccel = Vector.Cross(self.RailEnd2.Location - self.RailEnd1.Location, new Vector(0f, 0f, 1f)) * 400f;
            }

            public override void Bump(Actor a, Actor Other) => Touch(a, Other);
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) => a.SetLocation(a.OldLocation);

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BossRailMove)a;
                float fMoveDist = self.MoveSpeed * DeltaTime;
                self.vMoveDir = self.vMoveTo - self.Location;
                self.vMoveDir.Z = 0f;
                float D = self.vMoveDir.Size();
                self.vMoveDir = Normal(self.vMoveDir);
                if (D < 50f) self.vMoveDir *= (D + 50f) / 100f;
                self.MoveSmooth(self.vMoveDir * fMoveDist);
                var R = (self.Victim.Location - self.Location).Rotation();
                R.Pitch = 0;
                self.DesiredRotation = R;
                if (VSize2D(self.Location - self.vMoveTo) < fMoveDist)
                {
                    if (self.bDoDirectionChange && self.FRand() < 0.25f)
                    {
                        self.bDoDirectionChange = false;
                        self.GotoState("ShortWait");
                    }
                    else
                    {
                        switch (self.PlayerHarry.Difficulty)
                        {
                            case 0: self.ThrowNInARow = 2; break;
                            case 1: self.ThrowNInARow = 4; break;
                            case 2: self.ThrowNInARow = 6; break;
                        }
                        self.bDoDirectionChange = true;
                        self.GotoState("AttackHarry");
                    }
                }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                self.AirSpeed = 500f;
                self.PlayRunAnim();
                return Stop;
            }
        }

        /// <summary>state ShortWait: a laugh, then patrol again.</summary>
        public partial class ShortWait
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("prefly", 2.0f, 0.25f);
                        self.PlayDialogLoud("PC_PVS_happy01fx", default, 0f, false, 0f, self.RandRange(0.8f, 1.2f));
                        self.DesiredRotation = self.Rotation;
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.PlayRunAnim();
                        self.GotoState("PatrolForHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state AttackHarry: the wind-up (the first one sends TriggerToSendOnFirstThrow), then throwing.</summary>
        public partial class AttackHarry
        {
            static readonly string[] _labels = { "Begin", "Wait" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("prefly", 2.0f, 0.2f);
                        if (!self.bHaveThrownYet)
                        {
                            self.bHaveThrownYet = true;
                            self.TriggerEvent(self.TriggerToSendOnFirstThrow, self, self);
                        }
                        goto case 1;
                    case 1: // Wait:
                        self.DesiredRotation.Yaw = (self.Victim.Location - self.Location).Rotation().Yaw;
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.DesiredRotation.Yaw = (self.Victim.Location - self.Location).Rotation().Yaw;
                        self.GotoState("throwing");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state throwing: ThrowNInARow ectoplasm balls (throw anim, 17/30 s, the spell and a throw sound, 0.3 s apart), then patrol.</summary>
        public partial class throwing
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                switch (pc)
                {
                    case 0: // Begin:
                        self.DesiredRotation.Yaw = (self.Victim.Location - self.Location).Rotation().Yaw;
                        self.PlayAnim("throw", 1.0f, 0.2f);
                        self.Sleep(17.0f / 30.0f);
                        return 100;
                    case 100:
                    {
                        self.DesiredRotation.Yaw = (self.Victim.Location - self.Location).Rotation().Yaw;
                        self.ShootSpell();
                        var snd = self.FRand() < 0.5f ? "HPSounds.Critters_sfx.peeves_throw" : "HPSounds.Critters_sfx.peeves_throw2";
                        float vol = self.RandRange(0.6f, 1.0f), pitch = self.RandRange(0.8f, 1.2f);
                        self.PlaySound(new ObjRef(snd), SoundSlot.None, vol, false, 95000f, pitch);
                        self.ProjectileCount++;
                        if (self.ProjectileCount >= 3) self.ProjectileCount = 0;
                        if (self.ThrowNInARow - 1 > 0)
                        {
                            self.ThrowNInARow--;
                            var d = (self.Victim.Location - self.Location);
                            self.DesiredRotation.Yaw = new Vector(d.X, d.Y, 0f).Rotation().Yaw;
                            self.Sleep(0.3f);
                            return 101;
                        }
                        self.FinishAnim();
                        return 102;
                    }
                    case 101:
                        goto case 0;
                    case 102:
                        self.DesiredRotation.Yaw = (self.Victim.Location - self.Location).Rotation().Yaw;
                        self.GotoState("PatrolForHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateHit3: a backward loop in the air (a 100 uu circle at 4.5 rad/s), then faster patrolling (by hits and difficulty).</summary>
        public partial class stateHit3
        {
            public override bool FlyBackToVPosSave(BossRailMove self) => true;
            public override bool RespondToDamage(BossRailMove self) => false;

            public override void BeginState(Actor a)
            {
                var self = (BossRailMove)a;
                self.TempRotator = self.Rotation;
                self.TempRotator.Pitch = 0;
                self.TempTime = self.Level.TimeSeconds;
                self.vPosSave = self.Location;
            }

            public override void Tick(Actor a, float dtime)
            {
                var self = (BossRailMove)a;
                const float Radius = 100.0f;
                float theta = (self.Level.TimeSeconds - self.TempTime) * 4.5f;
                var V = new Vector((-(float)Math.Cos(theta) + 0.5f) * Radius, 0f, (float)Math.Sin(theta) * Radius);
                self.SetLocation(self.vPosSave + Rot(V, self.TempRotator));
                var R = self.TempRotator;
                R.Pitch = (int)(-theta * 32768.0f / 3.1415925f);
                self.SetRotation(R);
                if (theta >= 2.0f * 3.1415925f)
                {
                    self.SetRotation(self.TempRotator);
                    self.MoveSpeed = self.GroundSpeed + (self.GroundSpeedEnd - self.GroundSpeed) * self.iNumHits / self.iNumHitsToBeat;
                    if (self.PlayerHarry.Difficulty == 1) self.MoveSpeed *= 1.3f;
                    else if (self.PlayerHarry.Difficulty == 2) self.MoveSpeed *= 1.8f;
                    self.PlayRunAnim();
                    self.GotoState("PatrolForHarry");
                }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { ((BossRailMove)a).PlayHitSfx(); return Stop; }
        }
    }

    /// <summary>Hand port of hgame.BossEncounterTrigger: starts Harry's boss encounter and (optionally) triggers the boss.</summary>
    public partial class BossEncounterTrigger
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => DoTrigger(Other, EventInstigator);

        /// <summary>hgame.BossEncounterTrigger.DoTrigger: once — the encounter, Trigger's Touch (its Event), the boss(es) tagged Event triggered.</summary>
        public virtual void DoTrigger(Actor Other, Pawn EventInstigator)
        {
            if (bDisabled) return;
            ProcessTrigger();
            base.Global_Touch(Other);
            if (bSendTriggerToBoss)
                foreach (var Boss in AllActors<baseBoss>(Event)) Boss.Trigger(null, null);
        }

        /// <summary>hgame.BossEncounterTrigger.Touch: Harry only, once.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (!(Other is harry)) return;
            if (bDisabled) return;
            base.Global_Touch(Other);
            ProcessTrigger();
        }

        /// <summary>hgame.BossEncounterTrigger.ProcessTrigger: disabled; the first boss tagged Event; Harry's StartBossEncounter.</summary>
        public virtual void ProcessTrigger()
        {
            bDisabled = true;
            var vFixedFaceDirection = bFixedFaceDirection ? Rotation.Vector() : Vector.Zero;
            baseBoss Boss = null;
            foreach (var b in AllActors<baseBoss>(Event)) { Boss = b; break; }
            if (Boss == null && !bDontNeedABoss) return;
            foreach (var H in AllActors<harry>())
            {
                H.StartBossEncounter(Boss, bHarryShouldLockOntoBoss, bReverseInput, bKeepHarryFixed, bCanCast, vFixedFaceDirection, ForceSpellType, bExtendedTargetting, bDontShowBossMeter);
                break;
            }
        }
    }

    /// <summary>Hand port of hgame.spellEcto (Peeves' ectoplasm ball): seeks Harry slowly; hitting him hurts 15.</summary>
    public partial class spellEcto
    {
        public override void OnSpellInit() { if (TargetActor is harry) SeekSpeed = 0.5f; }
        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(Actor aHit, Vector HitLocation) => ((HPawn)aHit).HandleSpellEcto(this, HitLocation);

        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a) => a.Velocity = a.Rotation.Vector() * ((spellEcto)a).Speed;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (spellEcto)a;
                self.Global_Tick(DeltaTime);
                if (self.bDeleteMe) return;
                self.UpdateRotationWithSeeking(DeltaTime);
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }

            public override bool OnSpellHitHarry(baseSpell self, Actor aHit, Vector HitLocation)
            {
                var s = (spellEcto)self;
                aHit.TakeDamage(15, s.Instigator, Vector.Zero, Vector.Zero, Name.None);
                s.fxHitHarryParticleEffect = s.Spawn(s.fxHitHarryParticleEffectClass) as Engine.ParticleFX;
                return true;
            }
        }
    }

    public partial class HPawn
    {
        /// <summary>hgame.HPawn.SpawnSpellEx: a spell at a place and rotation, cast by this pawn at the target.</summary>
        public virtual baseSpell SpawnSpellEx(Type spellClass, Vector Loc, Rotator Rot, Actor aTarget = null)
        {
            var spell = Spawn(spellClass, null, default, Loc, Rot) as baseSpell;
            spell?.InitSpell(this, aTarget);
            return spell;
        }
    }

    /// <summary>Hand port of hgame.EnemyHealthManager (the boss bar's state; drawn by the HUD presentation).</summary>
    public partial class EnemyHealthManager
    {
        /// <summary>hgame.EnemyHealthManager.Start: the enemy; the bar texture is the presentation's (by EnemyHealthBar).</summary>
        public virtual void Start(HChar EnemyIn)
        {
            Enemy = EnemyIn;
            GotoState("DisplayEnemyHealth");
        }

        /// <summary>hgame.EnemyHealthManager.End.</summary>
        public virtual void End()
        {
            ((Level?.PlayerHarryActor as harry)?.myHUD as HPHud)?.RegisterEnemyHealth(null);
            bRegisteredWithHud = false;
            GotoState("Idle");
        }

        /// <summary>state DisplayEnemyHealth: registers with player 1's HUD.</summary>
        public partial class DisplayEnemyHealth
        {
            public override void Tick(Actor a, float fDelta)
            {
                var self = (EnemyHealthManager)a;
                if (!self.bRegisteredWithHud)
                {
                    if ((self.Level?.PlayerHarryActor as harry)?.myHUD is HPHud hud)
                    {
                        hud.RegisterEnemyHealth(self);
                        self.bRegisteredWithHud = true;
                    }
                    return;
                }
                // RenderHudItemManager's tail: "if (fEnemyHealth <= 0.0) End();" — the bar is drawn by the presentation
                // (Hp2HudRenderer), so the end at zero health is taken here, in the tick after the HUD registration (the
                // original ends it in the next frame the HUD draws it). FB1119 L70: without it the beaten Peeves' bar stayed.
                if (self.Enemy != null && self.Enemy.GetHealth() <= 0f) self.End();
            }
        }
    }

    public partial class HPHud
    {
        /// <summary>hgame.HPHud.RegisterEnemyHealth.</summary>
        public virtual void RegisterEnemyHealth(EnemyHealthManager EnemyHealth) => managerEnemyHealth = EnemyHealth;
    }

    public partial class BaseCam
    {
        /// <summary>state hgame.BaseCam.StateBossCam: boss settings on Harry; mouse offsets; look at the boss's camera target.</summary>
        public partial class StateBossCam
        {
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.InitSettings(self.CamSetBoss, true, false);
                self.InitTarget(self.PlayerHarry);
                self.InitPositionAndRotation(false);
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (BaseCam)a;
                self.ApplyMouseXToDestYaw(fTimeDelta, true);
                self.ApplyMouseYToDestPitch(fTimeDelta, true);
                var bt = self.PlayerHarry?.BossTarget;
                if (bt == null) { self.UpdateRotationUsingVectors(fTimeDelta); self.UpdatePosition(fTimeDelta); return; }   // Accessed None in the original
                var V = bt is baseBoss b ? b.GetCamTargetLoc() : bt.Location;
                self.rDestRotation = Normal(V - self.Location).Rotation();
                self.rDestRotation += self.rBossRotationOffset;
                self.UpdateRotationUsingVectors(fTimeDelta);
                self.UpdatePosition(fTimeDelta);
            }
        }
    }
}
