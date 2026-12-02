using System;
using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.10 (agent hp2boss-basilisk): the Adv12Chamber Basilisk boss fight. Ported: hgame.Basilisk (both battles: the first
// against the blinded head on the podium — turn to Harry, lunge / acid spit, hit reactions; the second from the four
// holes under the grates — listen, sniff, come out, lunge or spray; the eye-beam states reached only through its
// TweakSetting "EyeBeam"), baseBasilisk.ColObjTouch, BasiliskAnimChannel, BasiliskSpell, spellAcidSpit, SnakeVenomPool
// (and AcidSpitPool, defaults only), CHGrate, SnakeHead + spellSnakeHeadFire (the corridor of serpent heads), ActorChaser
// (the eye beam's target), HPParticle.BasilEyeGlow, Fawkes.PlayWingFlap; the sword Harry fights with: harry.ToggleUseSword
// / GetSwordFireTargetLoc, baseWand.ToggleUseSword and the sword branches of baseWand.Tick / ProjectileFire2 / CastSpell,
// spellSwordFire. Sources: work/hp2/src/hgame/<Class>.uc. Debug output (ClientMessage, Log, cm) is left out.

namespace HP.Game.HP2.hgame
{
    /// <summary>Class defaults (<c>Default.X</c>) read by the ports below; one constructed instance per class.</summary>
    static class BasilDefaults
    {
        static readonly Dictionary<Type, Actor> _d = new Dictionary<Type, Actor>();
        public static T Of<T>() where T : Actor
        {
            lock (_d) { if (!_d.TryGetValue(typeof(T), out var a)) _d[typeof(T)] = a = (Actor)Activator.CreateInstance(typeof(T)); return (T)a; }
        }

        /// <summary>Core.Object.VRand (UObject::execVRand): appFrand cube samples inside the unit sphere, normalized (as
        /// Bowtruckle.cs).</summary>
        public static Vector VRand(Actor a)
        {
            Vector v;
            do { v = new Vector(a.FRand() * 2f - 1f, a.FRand() * 2f - 1f, a.FRand() * 2f - 1f); } while (v.SizeSquared() > 1f);
            return Normal(v);
        }
    }

    /// <summary>Hand port of hgame.baseBasilisk.</summary>
    public partial class baseBasilisk
    {
        /// <summary>hgame.baseBasilisk.ColObjTouch: empty.</summary>
        public override void ColObjTouch(Actor Other, GenericColObj ColObj) { }
    }

    /// <summary>Hand port of hgame.Basilisk (see the file header).</summary>
    public partial class Basilisk
    {
        const int Stop = StateNode.Stop;
        static readonly string[] _begin = { "Begin" };

        static readonly ObjRef BasilAttackWarning00 = new ObjRef("HPSounds.Critters_sfx.BasilAttackWarning00");
        static readonly ObjRef BOW_taunt9 = new ObjRef("HPSounds.Critters_sfx.BOW_taunt9");
        static readonly ObjRef BOW_taunt1 = new ObjRef("HPSounds.Critters_sfx.BOW_taunt1");
        static readonly ObjRef ScreamDeath = new ObjRef("HPSounds.Critters_sfx.Basilisk_scream_death");
        static readonly ObjRef EyeBeamLoop = new ObjRef("HPSounds.Critters_sfx.BAS_eye_beam_loop");

        /// <summary>hgame.Basilisk.PostBeginPlay: the head channel (BasiliskAnimChannel on MainBoneName), the head/breast
        /// collision objects, the invisible player blocker at the hole, the floor height, the start hole, the eye glows
        /// (off), the four hole markers (HoleMarkerCommonTag + 0..3), the spit period.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            WaitingState = new Name("stateWait1");
            _AnimChannel = CreateBasilAnimChannel(MainBoneName);
            _AnimChannel?._SetOwner(this);
            MakeBasilHeadObj();
            MakeBasilBreastObj();
            _BlockPlayer = Spawn(typeof(HPawn)) as HPawn;
            if (_BlockPlayer != null)
            {
                _BlockPlayer.SetPhysics(EPhysics.PHYS_None);
                _BlockPlayer.SetCollision(true, false, true);
                _BlockPlayer.SetCollisionSize(40f, 50f);
                _BlockPlayer.bHidden = true;
            }
            Actor A = null;
            foreach (var a in AllActors<Actor>(new Name("BasiliskFloorMarker"))) { A = a; break; }
            FloorZ = A != null ? A.Location.Z : 0f;   // Accessed None reads 0
            foreach (var a in AllActors<Actor>(HoleMarkerCommonTag))
                if (VSize2D(a.Location - Location) < 70f) { BasilStartPoint = a; break; }
            AttackTimer = b1_TimeBetweenAttackStart;
            EyeGlowL = Spawn(typeof(HPParticle.BasilEyeGlow), this) as HPParticle.BasilEyeGlow;
            EyeGlowL?.AttachToOwner(new Name("Bone144"));
            EyeGlowL?.EnableEmission(false);
            EyeGlowR = Spawn(typeof(HPParticle.BasilEyeGlow), this) as HPParticle.BasilEyeGlow;
            EyeGlowR?.AttachToOwner(new Name("Bone118"));
            EyeGlowR?.EnableEmission(false);
            NumHoles = 4;
            for (int I = 0; I < NumHoles; I++)
                foreach (var a in AllActors<Actor>(new Name(HoleMarkerCommonTag.ToString() + I))) HoleMarker[I] = a;
            AcidSpitPeriod = 1.0f / AcidSpitFreq;
        }

        /// <summary>
        /// Engine.Actor.CreateAnimChannel (native 265, AT_Replace) as Basilisk.PostBeginPlay uses it: the channel spawned
        /// owned by the Basilisk with its mesh, DT_None, not colliding. **uncertain**: the native's spawn details (as
        /// harry.CreateHarryAnimChannel / Duellist).
        /// </summary>
        BasiliskAnimChannel CreateBasilAnimChannel(Name RootBone)
        {
            var ch = Spawn(typeof(BasiliskAnimChannel), this, default, Location, Rotation) as BasiliskAnimChannel;
            if (ch == null) return null;
            ch.Mesh = Mesh;
            ch.DrawType = EDrawType.DT_None;
            ch.SetCollision(false, false, false);
            ch.RootBoneName = RootBone;
            return ch;
        }

        /// <summary>The head channel (AT_Replace from MainBoneName) over the body's pose for bone queries: the head objects'
        /// trailer bones and BonePos follow the lunges and spits (rendered by the engine in the original).</summary>
        public override void GetAnimOverlay(out Name sequence, out float frame, out Name rootBone)
        {
            var ch = _AnimChannel;
            if (ch != null && !ch.bDeleteMe && !ch.AnimSequence.IsNone)
            {
                sequence = ch.AnimSequence; frame = ch.AnimFrame; rootBone = ch.RootBoneName;
                return;
            }
            base.GetAnimOverlay(out sequence, out frame, out rootBone);
        }

        /// <summary>Engine.Actor.BoneRot (native 328) for the head bone: the OrthoRotation of the bone's coords in the
        /// combined pose (HP.Sim's BoneRot answers the actor rotation: no skeletal evaluation there).</summary>
        Rotator HeadBoneRot(Name bone)
        {
            int n = BoneNumber(bone);
            return GetBoneCoordsWorld(n, out _, out var x, out var y, out var z) ? Pawn.OrthoRotationTrunc(x, y, z) : BoneRot(bone);
        }

        /// <summary>hgame.Basilisk.MakeBasilHeadObj: the head collision object on 'ani_Bone26' and a second one 60 uu in
        /// front of it (moved each tick).</summary>
        public virtual void MakeBasilHeadObj()
        {
            if (_BasiliskHeadColObj == null)
            {
                _BasiliskHeadColObj = Spawn(typeof(GenericColObj), this) as GenericColObj;
                if (_BasiliskHeadColObj != null)
                {
                    _BasiliskHeadColObj.AttachToOwner(new Name("ani_Bone26"));
                    _BasiliskHeadColObj.eVulnerableToSpell = ESpellType.SPELL_None;
                    _BasiliskHeadColObj.bIsHead = true;
                    _BasiliskHeadColObj.SetCollisionSize(HeadCollisionRadius * DrawScale * 0.5f, HeadCollisionRadius * DrawScale);
                }
            }
            if (_BasiliskHeadColObj2 == null)
            {
                _BasiliskHeadColObj2 = Spawn(typeof(GenericColObj), this) as GenericColObj;
                if (_BasiliskHeadColObj2 != null)
                {
                    _BasiliskHeadColObj2.eVulnerableToSpell = ESpellType.SPELL_None;
                    _BasiliskHeadColObj2.bIsHead = true;
                    _BasiliskHeadColObj2.SetCollisionSize(HeadCollisionRadius * DrawScale * 0.5f, HeadCollisionRadius * DrawScale);
                }
            }
        }

        /// <summary>hgame.Basilisk.MakeBasilBreastObj: the breast collision object on 'Bone17'.</summary>
        public virtual void MakeBasilBreastObj()
        {
            if (_BasiliskBreastColObj != null) return;
            _BasiliskBreastColObj = Spawn(typeof(GenericColObj), this) as GenericColObj;
            if (_BasiliskBreastColObj == null) return;
            _BasiliskBreastColObj.AttachToOwner(new Name("Bone17"));
            _BasiliskBreastColObj.eVulnerableToSpell = ESpellType.SPELL_None;
            _BasiliskBreastColObj.SetCollisionSize(HeadCollisionRadius * DrawScale * 0.5f, HeadCollisionRadius * DrawScale);
        }

        /// <summary>hgame.Basilisk.Trigger: toggles idle; out of idle Harry's noises come here and the first (or, after
        /// it, the second) battle starts. Ignored once beaten for good.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bBasilFinishedForGood) return;
            if (!bIdleState) bDidFirstBattle = true;
            bIdleState = !bIdleState;
            if (bIdleState) GotoState("stateIdle");
            else
            {
                if (PlayerHarry != null) PlayerHarry.HearHarryRecipient = this;
                GotoState(!bDidFirstBattle ? "stateInitBasil1" : "stateInitBasil2");
            }
        }

        /// <summary>hgame.Basilisk.GetCamTargetLoc: first battle the head offset (CamXOffset, CamZOffset) scaled and turned
        /// with the body; second battle the hole 50 above the floor.</summary>
        public override Vector GetCamTargetLoc()
        {
            if (!bDidFirstBattle) return Location + Rot(new Vector(CamXOffset, 0f, CamZOffset) * DrawScale, Rotation);
            return Location * new Vector(1f, 1f, 0f) + new Vector(0f, 0f, FloorZ + 50f);
        }

        /// <summary>hgame.Basilisk.GetTargetLocation: the head (±15 uu), or the hole 70 above the floor.</summary>
        public override Vector GetTargetLocation()
        {
            float f = 15f;
            if (!bDidFirstBattle)
                return _BasiliskHeadColObj.Location + new Vector(RandRange(-f, f), RandRange(-f, f), RandRange(-f, f));
            if (bHidden)
                return Location * new Vector(1f, 1f, 0f) + new Vector(0f, 0f, FloorZ + 70f) + new Vector(RandRange(-f, f), RandRange(-f, f), RandRange(-f, f));
            return _BasiliskHeadColObj.Location * new Vector(1f, 1f, 0f) + new Vector(0f, 0f, FloorZ + 70f) + new Vector(RandRange(-f, f), RandRange(-f, f), RandRange(-f / 4f, f / 4f));
        }

        /// <summary>hgame.Basilisk.GetHarryFaceLocation.</summary>
        public override Vector GetHarryFaceLocation() =>
            !bDidFirstBattle ? _BasiliskHeadColObj.Location : Location * new Vector(1f, 1f, 0f) + new Vector(0f, 0f, FloorZ + 70f);

        /// <summary>hgame.Basilisk.GetHarryMovementCenter.</summary>
        public override Vector GetHarryMovementCenter() => Location * new Vector(1f, 1f, 0f) + new Vector(0f, 0f, FloorZ + 50f);

        /// <summary>hgame.Basilisk.SetCamMode: the camera turns toward the Basilisk (horizontally).</summary>
        public override bool SetCamMode()
        {
            PlayerHarry.Cam.rDestRotation = Normal((Location - PlayerHarry.Location) * new Vector(1f, 1f, 0f)).Rotation();
            return true;
        }

        /// <summary>hgame.Basilisk.SnakePlayAnim: on the head channel (rate 0 means 1); the channel's done flag cleared.</summary>
        public virtual void SnakePlayAnim(Name Sequence, float Rate = default, float TweenTime = default, EAnimType Type = default, Name RootBone = default)
        {
            if (_AnimChannel == null) return;   // Accessed None
            _AnimChannel.bAnimDone = false;
            if (Rate == 0f) Rate = 1.0f;
            _AnimChannel.PlayAnim(Sequence, Rate, TweenTime, Type, RootBone);
        }

        /// <summary>hgame.Basilisk.SnakeLoopAnim: as SnakePlayAnim, looping.</summary>
        public virtual void SnakeLoopAnim(Name Sequence, float Rate = default, float TweenTime = default, float MinRate = default, EAnimType Type = default, Name RootBone = default)
        {
            if (_AnimChannel == null) return;
            _AnimChannel.bAnimDone = false;
            if (Rate == 0f) Rate = 1.0f;
            _AnimChannel.LoopAnim(Sequence, Rate, TweenTime, MinRate, Type, RootBone);
        }

        /// <summary>hgame.Basilisk.GetHealth: both operands are converted to float before dividing (native 172).</summary>
        public override float GetHealth() => Health / 100f;

        public virtual bool Global_BasilAcksHit(baseSpell spell) => true;
        public virtual float Global_GetBasilDamageScalar() => 1.0f;
        /// <summary>hgame.Basilisk.ShouldDodgeSpell: Harry more than 200 uu away.</summary>
        public virtual bool Global_ShouldDodgeSpell() => VSize2D(Victim.Location - Location) > 200f;
        public virtual void Global_BasilMunchesHarry() { }
        public virtual void Global_SaveCurrentStateName() => StateNameSave = GetStateName();

        /// <summary>hgame.Basilisk.PawnHearHarryNoise: while listening, where and when Harry was heard.</summary>
        public override void Global_PawnHearHarryNoise()
        {
            if (!bListenToHarry) return;
            bHaveHeardHarry = true;
            LastNoiseLoc = Victim.Location;
            TimeSinceLastHearNoise = 0f;
        }

        /// <summary>hgame.Basilisk.HideBasil: frozen 'birth' pose, 1000 uu down, hidden, the hole's smoke off.</summary>
        public virtual void HideBasil()
        {
            PlayAnim(new Name("birth"), 0f);
            SetLocation(Location + new Vector(0f, 0f, -1000f));
            bHidden = true;
            if (_BasilSmoke != null) _BasilSmoke.bEmit = false;   // Accessed None before MakeSmokeEyeEffects (stateInitBasil2)
        }

        /// <summary>hgame.Basilisk.RotateTo: the head's yaw (degrees, ±MaxHeadYaw) eased from the current one in Time, or at
        /// Rate (default HeadYawRate) degrees per second.</summary>
        public virtual void RotateTo(float Yaw, float Time = default, float Rate = default)
        {
            DesiredYaw = Yaw;
            if (DesiredYaw < -MaxHeadYaw) DesiredYaw = -MaxHeadYaw;
            else if (DesiredYaw > MaxHeadYaw) DesiredYaw = MaxHeadYaw;
            startYaw = ActualYaw;
            YawTime = 0f;
            if (Time != 0f) YawTimeDest = Time;
            else if (Rate != 0f) YawTimeDest = Abs(DesiredYaw - startYaw) / Rate;
            else YawTimeDest = Abs(DesiredYaw - startYaw) / HeadYawRate;
        }

        public virtual void RotateToHarry(float Time = default, float Rate = default) => RotateTo(DegreeRotToHarry(), Time, Rate);
        public virtual float DegreeRotToHarry(bool bReturnAsYaw = default) => DegreeRotToActor(Victim, bReturnAsYaw);   // Not the original (co-op, O2 round 3): Victim (Coop.cs)

        /// <summary>hgame.Basilisk.DegreeRotToActor: the actor's horizontal direction from 36 uu in front of the body,
        /// relative to the body in degrees (−180..180), or as a yaw (0..65535).</summary>
        public virtual float DegreeRotToActor(Actor A, bool bReturnAsYaw = default)
        {
            var SnakeLoc = Location + Rotation.Vector() * 36f;
            if (bReturnAsYaw) return ((A.Location - SnakeLoc) * new Vector(1f, 1f, 0f)).Rotation().Yaw & 65535;
            int YawToHarry = (((A.Location - SnakeLoc) * new Vector(1f, 1f, 0f)).Rotation().Yaw - Rotation.Yaw + 131072) & 65535;
            if (YawToHarry >= 32768) YawToHarry -= 65536;
            return YawToHarry * 360.0f / 65536f;
        }

        /// <summary>
        /// hgame.Basilisk.Tick (no Super call): out of idle — the second head object follows 60 uu in front of the head
        /// bone; the noise timers (turning to the last noise while it lasts); first battle the head yaw eased toward
        /// DesiredYaw drives the 'orient' frame; second battle Harry's last spell, about to pass the head, is dodged
        /// (left/right); aiming is a noise; the attack and damage timers.
        /// </summary>
        public override void Global_Tick(float dtime)
        {
            if (bIdleState) return;
            var R = HeadBoneRot(new Name("ani_Bone26"));
            if (_BasiliskHeadColObj2 != null && _BasiliskHeadColObj != null)
                _BasiliskHeadColObj2.MoveSmooth(_BasiliskHeadColObj.Location + R.Vector() * 60f - _BasiliskHeadColObj2.Location);
            TimeSinceLastHearNoise += dtime;
            if (TimeSinceLastHearNoise < 0.7f) HarryMakingNoiseTimer += dtime;
            else HarryMakingNoiseTimer = 0f;
            if (bRotateToDesired && HarryMakingNoiseTimer > 0f)
                DesiredRotation = ((LastNoiseLoc - Location) * new Vector(1f, 1f, 0f)).Rotation();
            if (!bDidFirstBattle)
            {
                if (YawTime < YawTimeDest)
                {
                    YawTime += dtime;
                    if (YawTime > YawTimeDest) YawTime = YawTimeDest;
                    ActualYaw = startYaw + (DesiredYaw - startYaw) * EaseBetween(YawTime / YawTimeDest);
                }
                else ActualYaw = DesiredYaw;
                AnimFrame = UMath.Clamp((ActualYaw + 90.0f) / 180.0f * 0.967f, 0f, 0.967f);
            }
            else if (ShouldDodgeSpell())
            {
                // Not the original (co-op, O2 round 3): every party Harry's last spell may be dodged, player 1's first.
                foreach (var caster in CoopParty())
                {
                    var A = (caster.Weapon as baseWand)?.LastCastedSpell;
                    if (A == null || A == LastDodgedSpell) continue;
                    var V = A.Location - _BasiliskHeadColObj.Location;
                    float D = VSize(V);
                    if (D < 350f)
                    {
                        float theta = (float)Math.Atan(SpellToHeadProximity / D);
                        var v2 = Vector.Cross(Normal(A.Velocity), V / D);
                        if (VSize(v2) < (float)Math.Sin(theta))
                        {
                            LastDodgedSpell = A;
                            SaveCurrentStateName();
                            GotoState(v2.Z > 0f ? "stateDodgeSpell_L" : "stateDodgeSpell_R");
                            break;
                        }
                    }
                }
            }
            if (Victim.PlayerIsAiming()) PawnHearHarryNoise();
            AttackTimer -= dtime;
            HarryDamageTimer += dtime;
            LastAnimFrame = AnimFrame;
        }

        public virtual void RealAnimEnd() { }

        /// <summary>hgame.Basilisk.MakeSmokeEyeEffects: the hole smoke (off).</summary>
        public virtual void MakeSmokeEyeEffects()
        {
            _BasilSmoke = Spawn(typeof(HPParticle.BasilEyeSmoke)) as HPParticle.BasilEyeSmoke;
            if (_BasilSmoke != null) _BasilSmoke.bEmit = false;
        }

        /// <summary>hgame.Basilisk.DoAttack2: stop listening; above Easy and Harry within the snap range the lunge, else the
        /// acid spray.</summary>
        public virtual void DoAttack2()
        {
            bListenToHarry = false;
            if (PlayerHarry.Difficulty > 0 && VSize2D(Victim.Location - Location) < HeadAttackFarthest_2 + 20f)
                GotoState("stateAttack_2_");
            else GotoState("stateAcidSpit");
        }

        /// <summary>hgame.Basilisk.PlayLungeAnim_2_: snap1..4 by Harry's distance (64 uu bands from HeadAttackNearest_2).</summary>
        public virtual void PlayLungeAnim_2_()
        {
            int W = (int)((HeadAttackFarthest_2 - HeadAttackNearest_2) / (4 - 1));
            int I = (int)((VSize2D(Victim.Location - Location) - HeadAttackNearest_2 + W / 2 + W / 4) / W);
            I = Math.Max(0, Math.Min(4 - 1, I));
            PlayAnim(new Name("snap" + (I + 1)), HeadAttackAnimRate, 0.2f);
        }

        /// <summary>
        /// hgame.Basilisk.CastSpitSpell: an acid spit from the head — aimed: on a trajectory to Harry in 1.3 s (Medium 0.5,
        /// Hard 0.18) with gravity −200, its height wobbling with the level time; else along the head. The head's spit
        /// sounds; first battle the pools shrink 5× faster.
        /// </summary>
        public virtual void CastSpitSpell(bool bAimAtHarry, bool bUseHeadYaw = default)
        {
            spellAcidSpit A;
            Vector V = default;
            if (bAimAtHarry)
            {
                float fTimeToHit = 1.3f;
                if (PlayerHarry.Difficulty == 1) fTimeToHit = 0.5f;
                else if (PlayerHarry.Difficulty == 2) fTimeToHit = 0.18f;
                V = ComputeTrajectoryByTime(_BasiliskHeadColObj.Location, Victim.Location, fTimeToHit, -200.0f);
                var R = V.Rotation();
                A = Spawn(typeof(spellAcidSpit), null, default, _BasiliskHeadColObj.Location, R) as spellAcidSpit;
                V.Z += 40f * (float)Math.Cos(8.0f * Level.TimeSeconds);
                if (A != null) A.Velocity = V;
            }
            else
            {
                var R = _BasiliskHeadColObj.Rotation;
                A = Spawn(typeof(spellAcidSpit), null, default, _BasiliskHeadColObj.Location, R) as spellAcidSpit;
            }
            if (A == null) return;   // Accessed None in the original (its sounds then still play from the head)
            A.FloorZ = FloorZ;
            _BasiliskHeadColObj.PlaySound(new ObjRef("HPSounds.Critters_sfx.Basilisk_spit_acid"), SoundSlot.Misc, BasilSoundVolume, false, BasilSoundRadius, RandRange(0.8f, 1.2f));
            A.PlaySound(new ObjRef("HPSounds.Critters_sfx.Basilisk_spit_acid2"), SoundSlot.Misc, BasilSoundVolume, false, BasilSoundRadius, RandRange(0.8f, 1.2f));
            if (!bDidFirstBattle) A.fPoolShrinkTimeMult = 0.2f;
        }

        /// <summary>hgame.Basilisk.BustOffTheGrate: the closed grate over this hole bursts open.</summary>
        public virtual bool BustOffTheGrate()
        {
            var A = FindClosestGrate();
            if (A == null) return false;
            A.PlaySound(new ObjRef("HPSounds.Adv11_COS.floor_grate_explode_open"), SoundSlot.None, BasilSoundVolume, false, BasilSoundRadius, RandRange(0.9f, 1.1f));
            A.Trigger(this, this);
            return true;
        }

        /// <summary>hgame.Basilisk.FindClosestGrate: a CHGrate within 64 uu (horizontally) not yet open.</summary>
        public virtual CHGrate FindClosestGrate()
        {
            foreach (var A in AllActors<CHGrate>())
                if (VSize2D(A.Location - Location) < 64f && !A.IsInState("OpenUp")) return A;
            return null;
        }

        /// <summary>hgame.Basilisk.PlayMovingThroughWallSound (no caller in the shipped script): one of three long hisses
        /// (Rand(5): 3 and 4 play nothing); returns its length less 0.5 s.</summary>
        public virtual float PlayMovingThroughWallSound(float Volume = default, bool bPlayFromHarry = default)
        {
            Actor A = bPlayFromHarry ? PlayerHarry : this;
            ObjRef snd = default;
            switch (Rand(5))
            {
                case 0: snd = new ObjRef("HPSounds.Critters_sfx.Basilisk_hiss_long1"); break;
                case 1: snd = new ObjRef("HPSounds.Critters_sfx.Basilisk_hiss_long2"); break;
                case 2: snd = new ObjRef("HPSounds.Critters_sfx.Basilisk_hiss_long3"); break;
            }
            if (Volume == 0f) Volume = RandRange(0.8f, 1.0f);
            float Pitch = RandRange(0.8f, 1.0f);
            A.PlaySound(snd, SoundSlot.None, Volume * BasilSoundVolume, false, BasilSoundRadius, Pitch);
            return GetSoundDuration(snd) / Pitch - 0.5f;
        }

        /// <summary>hgame.Basilisk.PlayAboutToAttackSound (no caller in the shipped script).</summary>
        public virtual float PlayAboutToAttackSound()
        {
            float Pitch = RandRange(0.8f, 1.0f);
            PlaySound(BasilAttackWarning00, SoundSlot.None, RandRange(0.6f, 1.0f) * BasilSoundVolume, false, BasilSoundRadius, Pitch);
            return GetSoundDuration(BasilAttackWarning00) / Pitch;
        }

        /// <summary>
        /// hgame.Basilisk.MoveToNewHole: the hole nearest Harry other than the last one (after the first death blow always
        /// hole 1); there, facing Harry ±OutHoleMaxRandYaw; the player blocker 100 above it and the smoke on it.
        /// </summary>
        public virtual void MoveToNewHole()
        {
            int iClosestHole = 0;
            if (bTookFirstDeathBlow) iClosestHole = 1;
            else
            {
                float ClosestHoleDist = 1000000.0f;
                for (int I = 0; I < NumHoles; I++)
                {
                    if (HoleMarker[I] == null) continue;   // Accessed None reads a zero location in the original
                    if (HoleMarker[I] != aLastHole && VSize2D(HoleMarker[I].Location - Victim.Location) < ClosestHoleDist)
                    {
                        ClosestHoleDist = VSize2D(HoleMarker[I].Location - Victim.Location);
                        iClosestHole = I;
                    }
                }
            }
            aLastHole = HoleMarker[iClosestHole];
            CurrentHole = iClosestHole;
            if (HoleMarker[CurrentHole] == null) return;
            SetLocation(HoleMarker[CurrentHole].Location);
            var R = ((Victim.Location - Location) * new Vector(1f, 1f, 0f)).Rotation();
            R.Yaw = (int)(R.Yaw + RandRange(-OutHoleMaxRandYaw, OutHoleMaxRandYaw));
            SetRotation(R);
            DesiredRotation = R;
            _BlockPlayer?.SetLocation2(HoleMarker[CurrentHole].Location + new Vector(0f, 0f, 100f));
            if (_BasilSmoke != null)
            {
                _BasilSmoke.SetLocation(HoleMarker[CurrentHole].Location + new Vector(0f, 0f, 10f));
                _BasilSmoke.bEmit = true;
            }
        }

        /// <summary>hgame.Basilisk.PlayHissSound (the channel's notify): a short hiss from the head, not when idle/beaten.</summary>
        public virtual void PlayHissSound()
        {
            if (bIdleState || bBasilFinishedForGood) return;
            var snd = Rand(2) == 0 ? new ObjRef("HPSounds.Critters_sfx.Basilisk_hiss_short1") : new ObjRef("HPSounds.Critters_sfx.Basilisk_hiss_short2");
            _BasiliskHeadColObj?.PlaySound(snd, SoundSlot.None, BasilSoundVolume, false, BasilSoundRadius, RandRange(0.8f, 1.2f));
        }

        /// <summary>hgame.Basilisk.StopEyeGlow: the beams gone, the glows off.</summary>
        public virtual void StopEyeGlow()
        {
            if (EyeBeam1 != null)
            {
                EyeBeam1.Destroy();
                EyeBeam2?.Destroy();
                EyeBeam1 = null;
                EyeBeam2 = null;
            }
            EyeGlowL?.Glow(0f);
            EyeGlowR?.Glow(0f);
        }

        /// <summary>hgame.Basilisk.DegRotAwayFromHarry: degrees off Harry by his sideways speed; to miss, ±23 more.</summary>
        public virtual float DegRotAwayFromHarry(bool bMissHarry = default)
        {
            float Z = Vector.Cross(Normal(Victim.Location - Location), Victim.Velocity).Z;
            Z = -Z * 0.05f;
            if (bMissHarry) Z += (Rand(2) * 2 - 1) * 23.0f;
            return Z;
        }

        public virtual bool AnimSequenceIsLunge() => true;
        public virtual void PlayRoarSound() { }

        /// <summary>hgame.Basilisk.PlayLungeSound: one of six attack roars from the head.</summary>
        public virtual void PlayLungeSound()
        {
            int r = Rand(6);
            _BasiliskHeadColObj?.PlaySound(new ObjRef("HPSounds.Critters_sfx.Basilisk_attack" + (r + 1)), SoundSlot.None, BasilSoundVolume, false, BasilSoundRadius, RandRange(0.8f, 1.2f));
        }

        /// <summary>hgame.Basilisk.PlayLungeAnim: lunge_1..6 on the head channel by Harry's distance (64 uu bands).</summary>
        public virtual void PlayLungeAnim()
        {
            int W = (int)((HeadAttackFarthest - HeadAttackNearest) / (6 - 1));
            int I = (int)((VSize2D(Victim.Location - Location) - HeadAttackNearest + W / 2 + W * 0.3f) / W);
            I = Math.Max(0, Math.Min(6 - 1, I));
            SnakePlayAnim(new Name("lunge_" + (I + 1)), HeadAttackAnimRate, 0.2f);
        }

        /// <summary>hgame.Basilisk.PlayLungeFromHoleAnim (no caller in the shipped script).</summary>
        public virtual void PlayLungeFromHoleAnim(int part)
        {
            int W = (int)((HeadAttackFarthest - HeadAttackNearest) / (6 - 1));
            int I = (int)((VSize2D(Victim.Location - Location) - HeadAttackNearest + W / 2 + W / 4) / W);
            I = Math.Max(0, Math.Min(6 - 1, I));
            SnakePlayAnim(new Name(part < 4 ? "snap_" + (I + 1) + "_" + part : "roar_" + (I + 1)), HeadAttackAnimRate, 0.2f);
        }

        /// <summary>hgame.Basilisk.SetAttackTimer: first battle b1 start + (start − end)·Health/100, ±a third; second
        /// battle 1..AttackPeriod2 s.</summary>
        public virtual void SetAttackTimer()
        {
            if (!bDidFirstBattle)
            {
                float t = b1_TimeBetweenAttackStart + (b1_TimeBetweenAttackStart - b1_TimeBetweenAttackEnd) * Health / 100f;
                AttackTimer = t + RandRange(-t / 3f, t / 3f);
            }
            else AttackTimer = RandRange(1.0f, AttackPeriod2);
        }

        /// <summary>hgame.Basilisk.CastEyeSpell (no caller in the shipped script): two BasiliskSpells from the eyes.</summary>
        public virtual void CastEyeSpell(bool bMissHarry)
        {
            float angleSpread = 3.0f, angleOffset;
            bEyeShootToggle = !bEyeShootToggle;
            angleOffset = bEyeShootToggle ? 0f : -angleSpread;
            if (bMissHarry) angleOffset += DegRotAwayFromHarry() + 17.0f * (Rand(2) * 2 - 1);
            else angleOffset -= DegRotAwayFromHarry();
            float D = VSize(Victim.Location - _BasiliskHeadColObj.Location);
            var eyeL = BonePos(new Name("Bone144"));
            var V = Normal(Victim.Location + new Vector(0f, 0f, Victim.BaseEyeHeight / 3f) - eyeL);
            var spell = Spawn(typeof(BasiliskSpell), null, default, eyeL) as BasiliskSpell;
            spell?.Init(V, SpellDamageAmount, SpellInitialDrawScale, SpellEndDrawScale, D + 200f, SpellStartSpeed, SpellEndSpeed, (int)(angleOffset * 65536 / 360));
            if (spell != null) spell.bActive = true;
            var eyeR = BonePos(new Name("Bone118"));
            V = Normal(Victim.Location + new Vector(0f, 0f, Victim.BaseEyeHeight / 3f) - eyeR);
            spell = Spawn(typeof(BasiliskSpell), null, default, eyeR) as BasiliskSpell;
            spell?.Init(V, SpellDamageAmount, SpellInitialDrawScale, SpellEndDrawScale, D + 200f, SpellStartSpeed, SpellEndSpeed, (int)((angleOffset + angleSpread) * 65536 / 360));
            if (spell == null) return;
            spell.bActive = true;
            spell.PlaySound(new ObjRef("HPSounds.Critters_sfx.Basilisk_eyes_shoot"), SoundSlot.None, BasilSoundVolume, false, BasilSoundRadius);
        }

        public virtual int GetRealHeadYaw() => (int)(Rotation.Yaw + ActualYaw * 65536 / 360) & 65535;

        public virtual void SetRandomDesiredYawOffset(int YawOffset)
        {
            float Yaw = ActualYaw + RandRange(-YawOffset, YawOffset);
            if (Yaw < -MaxHeadYaw) Yaw = -MaxHeadYaw;
            else if (Yaw > MaxHeadYaw) Yaw = MaxHeadYaw;
            RotateTo(Yaw);
        }

        /// <summary>
        /// hgame.Basilisk.BasilHitBySpell: only the sword's fire hurts, not when idle. Damage (truncated) × scalar, halved
        /// in the second battle, ×0.75 Medium / ×0.5 Hard. At 0: in the second battle away from hole 1 one more life
        /// (Health 1, bTookFirstDeathBlow: it comes out of hole 1 next), else beaten. Alive: the hit reaction if
        /// acknowledged, else (first battle) an ouch.
        /// </summary>
        public virtual void Global_BasilHitBySpell(baseSpell spell, Vector HitLocation)
        {
            if (!(spell is spellSwordFire sf)) return;
            if (bIdleState) return;
            CoopProvokedBy(spell.Owner);   // Not the original (co-op, O2 round 3): the sword's owner draws the attacks (Coop.cs)
            int DamageAmount = (int)sf.Damage;
            DamageAmount = (int)(DamageAmount * GetBasilDamageScalar());
            if (bDidFirstBattle) DamageAmount = (int)(DamageAmount * 0.5f);
            if (PlayerHarry.Difficulty == 1) DamageAmount = (int)(DamageAmount * 0.75f);
            else if (PlayerHarry.Difficulty == 2) DamageAmount = (int)(DamageAmount * 0.5f);
            Health -= DamageAmount;
            if (Health <= 0)
            {
                if (bDidFirstBattle && aLastHole != HoleMarker[1])
                {
                    bTookFirstDeathBlow = true;
                    Health = 1;
                }
                else
                {
                    Health = 0;
                    BeatBoss();
                }
            }
            if (Health > 0)
            {
                if (BasilAcksHit(spell)) GotoState("stateHit");
                else if (!bDidFirstBattle)
                {
                    int r = Rand(3);
                    tempSound = new ObjRef("HPSounds.Critters_sfx.Basilisk_ouch" + (r + 1));
                    PlaySound(tempSound, SoundSlot.None, BasilSoundVolume, false, BasilSoundRadius);
                }
            }
        }

        /// <summary>hgame.Basilisk.StartBossEncounter: health 100; Harry's cursor always on, strafing, no camera centring;
        /// first battle the camera pitch range, the aim raised and the eye beam's chaser; second battle a level aim.</summary>
        public override void StartBossEncounter()
        {
            base.StartBossEncounter();
            ConfigureSwordAim(PlayerHarry);
            if (!bDidFirstBattle)
            {
                aEyeTarget = PlayerHarry.Spawn(typeof(ActorChaser), PlayerHarry) as ActorChaser;
                if (aEyeTarget != null)
                {
                    aEyeTarget.AirSpeed = BeamChaseSpeed;
                    aEyeTarget.AccelRate = BeamChaseAccel;
                }
            }
        }

        void ConfigureSwordAim(harry h)
        {
            h.makeTarget();
            if (h.SpellCursor != null) h.SpellCursor.bSpellCursorAlwaysOn = true;
            h.bStrafe = 1;
            h.bAutoCenterCamera = false;
            if (h.Cam != null)
            {
                h.Cam.fDistanceScalarMin = 0.05f;
                h.Cam.fCurrentMinPitch = bDidFirstBattle ? -7000f : -4000f;
                h.Cam.fCurrentMaxPitch = bDidFirstBattle ? 7000f : 10000f;
            }
            h.AimRotOffset = new Rotator(bDidFirstBattle ? 0 : 3500, 0, 0);
        }

        // Co-op partners join the active encounter when they can walk, including seats added during the fight.
        // The lead player's encounter owns the boss health, state machine and cut-scene triggers.
        internal void JoinSwordFight(harry partner)
        {
            if (partner.BossTarget == this || !(partner.Weapon is baseWand) || !World.IsActivePartyMember(partner)) return;
            partner.BossTarget = this;
            partner.bCanCast = true;
            if (!partner.bHarryUsingSword) partner.ToggleUseSword();
            ConfigureSwordAim(partner);
        }

        /// <summary>
        /// hgame.Basilisk.BeatBoss: first battle — eyes off, the chaser gone, TrigEventWhenDefeated (InitiateStageTwo);
        /// second — TrigEventWhenDefeated2 (InitiateHarryVictorious). Pools and spits harmless; Harry's cursor and camera
        /// back, the encounter over. Second battle: the collision objects and blocker gone, beaten for good (stateInactive);
        /// first: idle.
        /// </summary>
        public override void BeatBoss()
        {
            if (!bDidFirstBattle)
            {
                StopEyeGlow();
                aEyeTarget?.Destroy();
                aEyeTarget = null;
                SendDefeatedTrigger();
            }
            else SendDefeatedTrigger2();
            foreach (var pool in AllActors<SnakeVenomPool>()) pool.iDamage = 0;
            foreach (var spit in AllActors<spellAcidSpit>()) { spit.bSpawnPool = false; spit.iDamage = 0; }
            StopSwordFight(PlayerHarry);
            foreach (var partner in AllActors<harry>())
            {
                if (partner.PlayerIndex > 0 && partner.BossTarget == this) StopSwordFight(partner);
            }
            if (bDidFirstBattle)
            {
                _BasiliskHeadColObj?.Destroy();
                _BasiliskBreastColObj?.Destroy();
                _BlockPlayer?.Destroy();
                bBasilFinishedForGood = true;
                GotoState("stateInactive");
            }
            else GotoState("stateIdle");
            bIdleState = true;
            bDidFirstBattle = true;
        }

        static void StopSwordFight(harry h)
        {
            if (h.SpellCursor != null)
            {
                h.SpellCursor.bSpellCursorAlwaysOn = false;
                h.SpellCursor.EnableEmission(false);
            }
            h.bAutoCenterCamera = true;
            if (h.PlayerIndex > 0)
            {
                h.StopAiming();
                if (h.bHarryUsingSword) h.ToggleUseSword();
                h.AimRotOffset = default;
            }
            else h.TurnOffSpellCursor();
            h.StopBossEncounter();
        }

        /// <summary>
        /// hgame.Basilisk.ColObjTouch: Harry touching a head object (at most every 0.333 s): a bite (HeadDamage; the head
        /// object's bIsHead) or the tail damage; the sword's fire on a visible Basilisk is a hit (on the breast ×
        /// BreastHitDamageMult).
        /// </summary>
        public override void ColObjTouch(Actor Other, GenericColObj ColObj)
        {
            if (Other is harry h && (ColObj == _BasiliskHeadColObj || ColObj == _BasiliskHeadColObj2))
            {
                if (HarryDamageTimer > 0.333f)
                {
                    HarryDamageTimer = 0f;
                    if (ColObj.bIsHead)
                    {
                        int r = Rand(5);
                        PlaySound(new ObjRef("HPSounds.Critters_sfx.PIX_bite" + (r + 1)), SoundSlot.None, BasilSoundVolume, false, BasilSoundRadius, RandRange(0.6f, 0.8f));
                        h.TakeDamage((int)HeadDamage, this, ColObj.Location, Vector.Zero, Name.None);
                        BasilMunchesHarry();
                    }
                    else h.TakeDamage((int)TailDamage, this, ColObj.Location, Vector.Zero, Name.None);
                }
            }
            else if (Other is spellSwordFire sf)
            {
                if (!bHidden)
                {
                    if (ColObj == _BasiliskBreastColObj) sf.Damage *= BreastHitDamageMult;
                    BasilHitBySpell(sf, Other.Location);
                }
            }
        }

        /// <summary>hgame.Basilisk.MoveToRandomVisibleHole (no caller in the shipped script).</summary>
        public virtual void MoveToRandomVisibleHole()
        {
            int ClosestNonVisibleHoleIdx = 0, numHoles = 0, NumVisibleHoles = 0;
            float ClosestNonVisibleHoleDist = 1000000.0f;
            var VisibleHoles = new Actor[20];
            var Holes = new Actor[20];
            var vDir = Normal(PlayerHarry.Rotation.Vector() * new Vector(1f, 1f, 0f));
            foreach (var A in AllActors<Actor>(HoleMarkerCommonTag))
            {
                if (numHoles >= 20) break;
                if (Vector.Dot(vDir, Normal((A.Location - PlayerHarry.Location) * new Vector(1f, 1f, 0f))) > 0.5f) VisibleHoles[NumVisibleHoles++] = A;
                else if (VSize2D(A.Location - PlayerHarry.Location) < ClosestNonVisibleHoleDist)
                {
                    ClosestNonVisibleHoleDist = VSize2D(A.Location - PlayerHarry.Location);
                    ClosestNonVisibleHoleIdx = numHoles;
                }
                Holes[numHoles++] = A;
            }
            Actor B;
            if (FRand() < 0.2f) B = Holes[Rand(numHoles)];
            else if (NumVisibleHoles == 0 || (NumVisibleHoles == 1 && FRand() < 0.5f)) B = Holes[ClosestNonVisibleHoleIdx];
            else B = VisibleHoles[Rand(NumVisibleHoles)];
            if (B != null) SetLocation(B.Location);
        }

        /// <summary>hgame.Basilisk.TweakSetting (debug console): SpellStartSpeed, CamZOffset, EyeBeam; else the boss's.</summary>
        public override void TweakSetting(string S)
        {
            string Command = ParseDelimitedString(S, " ", 1, false);
            string v1 = ParseDelimitedString(S, " ", 2, false);
            if (string.Equals(Command, "SpellStartSpeed", StringComparison.OrdinalIgnoreCase)) { if (v1 != "") SpellStartSpeed = UStr.ToFloat(v1); }
            else if (string.Equals(Command, "CamZOffset", StringComparison.OrdinalIgnoreCase)) { if (v1 != "") CamZOffset = UStr.ToFloat(v1); }
            else if (string.Equals(Command, "EyeBeam", StringComparison.OrdinalIgnoreCase)) bUseEyeBeam = true;
            else base.TweakSetting(S);
        }

        // ---------------------------------------------------------------- states

        /// <summary>auto state StateStartup: (triggering itself once if asked, Harry then invulnerable) the frozen 'birth'
        /// pose every 2 s.</summary>
        public partial class StateStartup
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                if (self.bTriggerSelfAtStartup)
                {
                    self.bTriggerSelfAtStartup = false;
                    self.Trigger(null, null);
                    if (self.PlayerHarry != null) self.PlayerHarry.bFraserMode = true;
                    if (self.StateNode is not StateStartup) return Stop;   // the Trigger left this state
                }
                self.PlayAnim(new Name("birth"), 0f);
                self.Sleep(2.0f);
                return 0;
            }
        }

        public partial class stateIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { if (pc == 0) { a.Sleep(2.0f); return 1; } return Stop; }
        }

        public partial class stateHidden
        {
            public override void BeginState(Actor a) => ((Basilisk)a).HideBasil();
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { if (pc == 0) { a.Sleep(2.0f); return 1; } return Stop; }
        }

        /// <summary>state stateInitBasil1: the arena's player blockers near Harry block; the head channel's 'birth' over
        /// the frozen 'orient' pose; then the first battle's waiting state, the first attack 3.5 s on.</summary>
        public partial class stateInitBasil1
        {
            public override void BeginState(Actor a)
            {
                var self = (Basilisk)a;
                foreach (var A in self.AllActors<global::HP.Game.HP2.Engine.BlockPlayer>())
                    if (VSize(A.Location - self.PlayerHarry.Location) < 800f) A.SetCollision(A.bCollideActors, A.bBlockActors, true);
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim(new Name("orient"));
                        self.AnimFrame = 0.5f;
                        self.AnimRate = 0f;
                        self.SnakePlayAnim(new Name("birth"));
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.AttackTimer = 3.5f;
                        self.BasilNextState = new Name("stateWait1");
                        self.WaitingState = new Name("stateWait1");
                        self.GotoState(self.WaitingState);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>
        /// state stateWait1 (first battle): idle on the head channel, the head following Harry (40°/s) until the attack
        /// timer runs out; then quickly (120°/s) at him: in lunge range stateAttack, else stateAcidSpit1. A hit while
        /// waiting attacks at once; small hits (below MinDamageToBotherBasil) are not acknowledged.
        /// </summary>
        public partial class stateWait1
        {
            public override void EndState(Actor a) => a.SetTimer(0f, false);

            public override void BasilHitBySpell(Basilisk self, baseSpell spell, Vector HitLocation)
            {
                self.Global_BasilHitBySpell(spell, HitLocation);
                self.bGotHitDuringIdle = true;
                self.AttackTimer = 0f;
            }

            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => spell.Damage >= self.MinDamageToBotherBasil;

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.bGotHitDuringIdle = false;
                        self.AttackAttemptCount = 0;
                        if (self.bUseEyeBeam) { self.GotoState("stateEyeSpell"); return Stop; }
                        goto case 1;
                    case 1:
                        self.SnakeLoopAnim(new Name("Idle"), self.RandRange(0.5f, 0.7f), 0.7f);
                        self.RotateToHarry(0f, 40.0f);
                        goto case 2;
                    case 2:
                        self.Sleep(0.001f);
                        return 3;
                    case 3:
                        if (self.ActualYaw != self.DesiredYaw) goto case 2;
                        if (!(self.AttackTimer <= 0f)) goto case 1;
                        self.RotateToHarry(0f, 120.0f);
                        goto case 4;
                    case 4:
                        self.Sleep(0.001f);
                        return 5;
                    case 5:
                        if (self.ActualYaw != self.DesiredYaw) goto case 4;
                        if (VSize2D(self.Victim.Location - self.Location) < self.HeadAttackFarthest + 20f)
                        {
                            self.bGotHitDuringWarmUp = false;
                            self.AttackAttemptCount = 0;
                            self.GotoState("stateAttack");
                        }
                        else self.GotoState("stateAcidSpit1");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateAcidSpit1 (first battle): the 'spit' anim on the head channel; between frames 10/46 and
        /// 38/46 a spit at Harry every AcidSpitPeriod; the head follows Harry; no dodging; every hit acknowledged.</summary>
        public partial class stateAcidSpit1
        {
            public override void BeginState(Actor a) { var self = (Basilisk)a; self.AcidSpitTimeSinceLastSpit = self.AcidSpitPeriod; }

            public override void Tick(Actor a, float dtime)
            {
                var self = (Basilisk)a;
                self.Global_Tick(dtime);
                var ch = self._AnimChannel;
                if (ch != null && ch.AnimSequence == new Name("spit") && ch.AnimFrame >= 10.0f / 46.0f && ch.AnimFrame <= 38.0f / 46.0f)
                {
                    self.AcidSpitTimeSinceLastSpit += dtime;
                    if (self.AcidSpitTimeSinceLastSpit >= self.AcidSpitPeriod)
                    {
                        while (self.AcidSpitTimeSinceLastSpit >= self.AcidSpitPeriod) self.AcidSpitTimeSinceLastSpit -= self.AcidSpitPeriod;
                        self.CastSpitSpell(true, true);
                    }
                }
                self.RotateToHarry();
            }

            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => true;
            public override bool ShouldDodgeSpell(Basilisk self) => false;

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.SnakePlayAnim(new Name("spit"), 0.75f, 0.5f);
                        goto case 1;
                    case 1:
                        if (self._AnimChannel != null && !self._AnimChannel.bAnimDone) { self.Sleep(1E-05f); return 1; }
                        self.SetAttackTimer();
                        self.GotoState(self.WaitingState);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateInitBasil2: the second battle — Harry's encounter (no lock-on, may cast), turning to desired,
        /// hidden, the hole smoke; waiting state stateWait2, after a hit stateRetreat.</summary>
        public partial class stateInitBasil2
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                self.PlayerHarry.StartBossEncounter(self, false, false, false, true, Vector.Zero, ESpellType.SPELL_None, false, false);
                self.bRotateToDesired = true;
                self.SetPhysics(EPhysics.PHYS_Rotating);
                self.HideBasil();
                self.MakeSmokeEyeEffects();
                self.WaitingState = new Name("stateWait2");
                self.BasilNextState = new Name("stateRetreat");
                self.GotoState(self.WaitingState);
                return Stop;
            }
        }

        /// <summary>
        /// state stateWait2: the attack timer; listening; the warning growl and two slowed taunts from Harry's place (their
        /// lengths timed); to the hole nearest Harry; a closed grate there rattles (view shake, 1 s); then out of the hole.
        /// </summary>
        public partial class stateWait2
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                var h = self.PlayerHarry;
                switch (pc)
                {
                    case 0:
                        self.SetAttackTimer();
                        self.bListenToHarry = true;
                        self.NumSpellsDodged = 0;
                        h.PlaySound(BasilAttackWarning00, SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius, 0.75f);
                        self.TempFloat = self.GetSoundDuration(BOW_taunt9) / 0.3f;
                        h.PlaySound(BOW_taunt9, SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius, 0.3f);
                        self.Sleep(self.TempFloat - 0.5f);
                        return 1;
                    case 1:
                        self.TempFloat = self.GetSoundDuration(BOW_taunt1) / 0.6f;
                        h.PlaySound(BOW_taunt1, SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius, 0.6f);
                        self.Sleep(self.TempFloat - 0.75f);
                        return 2;
                    case 2:
                        self.MoveToNewHole();
                        if (self.FindClosestGrate() != null)
                        {
                            self.FindClosestGrate().OnEvent(new Name("rattle"));
                            h.ShakeView(0.5f, 50.0f, 50.0f);
                            self.FindClosestGrate().PlaySound(new ObjRef("HPSounds.Adv11_COS.floor_grate_warning_rattle"), SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius, 0.9f);
                            self.Sleep(1.0f);
                            return 3;
                        }
                        goto case 3;
                    case 3:
                        self.GotoState("stateComeOutAndSniff1");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateComeOutAndSniff1: visible; the grate bursts (a big shake) or a small shake; 'OutHole'.</summary>
        public partial class stateComeOutAndSniff1
        {
            public override bool ShouldDodgeSpell(Basilisk self) => self.Global_ShouldDodgeSpell() && self.AnimFrame >= 5.0f / 85.0f;
            public override float GetBasilDamageScalar(Basilisk self) => 1.0f;

            public override void BeginState(Actor a)
            {
                var self = (Basilisk)a;
                self.bHidden = false;
                self.bHaveHeardHarry = false;
                self.bAttackAfterBeingHit = true;
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        if (self.BustOffTheGrate()) self.PlayerHarry.ShakeView(1.5f, 150.0f, 150.0f);
                        else self.PlayerHarry.ShakeView(0.75f, 50.0f, 50.0f);
                        self.PlayAnim(new Name("OutHole"), 0.8f);
                        self._BasiliskHeadColObj?.PlaySound(new ObjRef("HPSounds.Critters_sfx.BAS_OutHole"), SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius, self.RandRange(0.8f, 1.0f));
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.GotoState("ComeOutAndSniff1a");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state ComeOutAndSniff1a: heard Harry on the way out → attack; else sniff.</summary>
        public partial class ComeOutAndSniff1a
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                if (self.bHaveHeardHarry)
                {
                    self.bAttackAfterBeingHit = false;
                    self.GotoState("stateAttackFromHole");
                    return Stop;
                }
                self.GotoState("stateComeOutAndSniff2");
                return Stop;
            }
        }

        /// <summary>state stateComeOutAndSniff2: a sniff (one of three sounds); Harry within BasilSniffDistance of the head
        /// (checked every 0.25 s) or a noise → attack; else back in.</summary>
        public partial class stateComeOutAndSniff2
        {
            public override void Timer(Actor a)
            {
                var self = (Basilisk)a;
                if (VSize2D(self.Victim.Location - self._BasiliskHeadColObj.Location) < self.BasilSniffDistance)
                {
                    self.bAttackAfterBeingHit = false;
                    self.GotoState("stateAttackFromHole");
                }
            }

            public override void EndState(Actor a) => a.SetTimer(0f, false);

            public override void PawnHearHarryNoise(HPawn s)
            {
                var self = (Basilisk)s;
                self.Global_PawnHearHarryNoise();
                self.bAttackAfterBeingHit = false;
                self.GotoState("stateAttackFromHole");
            }

            public override float GetBasilDamageScalar(Basilisk self) => 1.0f;

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.SetTimer(0.25f, true);
                        self.PlayAnim(new Name("sniff"), 1.0f, 0.2f);
                        int r = self.Rand(3);
                        self._BasiliskHeadColObj?.PlaySound(new ObjRef("HPSounds.Critters_sfx.Basilisk_sniff" + (r + 1)), SoundSlot.None, null, false, self.BasilSoundRadius, self.RandRange(0.8f, 1.0f));
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.GotoState("stateComeOutAndSniff3");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateComeOutAndSniff3: 'GoBack', the attack timer, hidden; waiting again.</summary>
        public partial class stateComeOutAndSniff3
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => GoBackAndWait((Basilisk)a, pc, 0.2f);
        }

        /// <summary>'GoBack' (tween <paramref name="tween"/>), FinishAnim, SetAttackTimer, HideBasil, the waiting state.</summary>
        static int GoBackAndWait(Basilisk self, int pc, float tween)
        {
            if (pc == 0)
            {
                self.PlayAnim(new Name("GoBack"), 1.0f, tween);
                self.FinishAnim();
                return 1;
            }
            self.SetAttackTimer();
            self.HideBasil();
            self.GotoState(self.WaitingState);
            return Stop;
        }

        /// <summary>state stateAttackFromHole: 'Hiss', a shake and the blinded scream; then the attack. A strong hit while
        /// warming up → stateHitThenAttack_2_.</summary>
        public partial class stateAttackFromHole
        {
            public override void BeginState(Actor a) => ((Basilisk)a).bGotHitDuringWarmUp = false;
            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;
            public override bool ShouldDodgeSpell(Basilisk self) => false;

            public override void BasilHitBySpell(Basilisk self, baseSpell spell, Vector HitLocation)
            {
                self.Global_BasilHitBySpell(spell, HitLocation);
                if (spell.Damage >= self.MinDamageToBotherBasil)
                {
                    self.bGotHitDuringWarmUp = true;
                    self.GotoState("stateHitThenAttack_2_");
                }
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim(new Name("Hiss"), 1.0f, 0.2f);
                        self.PlayerHarry.ShakeView(1.5f, 50.0f, 50.0f);
                        self._BasiliskHeadColObj?.PlaySound(new ObjRef("HPSounds.Critters_sfx.Basilisk_scream_blinded"), SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius, self.RandRange(0.9f, 1.1f));
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.DoAttack2();
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateHitThenAttack_2_: a fast 'Hiss' and a shake, then the attack.</summary>
        public partial class stateHitThenAttack_2_
        {
            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                if (pc == 0)
                {
                    self.PlayAnim(new Name("Hiss"), self.b2_SprayWarningAnimRate, 1.0f);
                    self.PlayerHarry.ShakeView(1.5f, 50.0f, 50.0f);
                    self.FinishAnim();
                    return 1;
                }
                self.DoAttack2();
                return Stop;
            }
        }

        /// <summary>state stateAttack_2_: the snap at Harry (hit while warming up: aimed to miss; a still Harry exactly; a
        /// moving one led); then back into the hole. A bite after a warm-up hit → stateHit_2_.</summary>
        public partial class stateAttack_2_
        {
            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;
            public override bool ShouldDodgeSpell(Basilisk self) => false;

            public override void BasilHitBySpell(Basilisk self, baseSpell spell, Vector HitLocation)
            {
                self.Global_BasilHitBySpell(spell, HitLocation);
                if (spell.Damage >= self.MinDamageToBotherBasil) self.bGotHitDuringWarmUp = true;
            }

            public override void BasilMunchesHarry(Basilisk self)
            {
                if (self.bGotHitDuringWarmUp) self.GotoState("stateHit_2_");
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                var h = self.Victim;
                switch (pc)
                {
                    case 0:
                        if (self.bGotHitDuringWarmUp)
                            self.DesiredRotation.Yaw = (int)((h.Location - self.Location).Rotation().Yaw + self.DegRotAwayFromHarry(true) * 65536.0f / 360.0f);
                        else if (VSize(h.Velocity) <= 20f)
                            self.DesiredRotation.Yaw = (h.Location - self.Location).Rotation().Yaw;
                        else
                            self.DesiredRotation.Yaw = (int)((h.Location - self.Location).Rotation().Yaw - self.DegRotAwayFromHarry() * 65536.0f / 360.0f);
                        self.bGotHitDuringWarmUp = false;
                        self.PlayLungeAnim_2_();
                        h.ShakeView(0.5f, 100.0f, 100.0f);
                        self.PlayLungeSound();
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.PlayAnim(new Name("GoBack"), 1.0f, 0.1f);
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.SetAttackTimer();
                        self.HideBasil();
                        self.GotoState(self.WaitingState);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateAcidSpit (second battle): 'Spray' (looped once); between AcidSpitStartFrame and
        /// AcidSpitEndFrame a spit at Harry every AcidSpitPeriod; the body turns to Harry; then back into the hole.</summary>
        public partial class stateAcidSpit
        {
            public override void BeginState(Actor a) { var self = (Basilisk)a; self.AcidSpitTimeSinceLastSpit = self.AcidSpitPeriod; }

            public override void Tick(Actor a, float dtime)
            {
                var self = (Basilisk)a;
                self.Global_Tick(dtime);
                if (self.AnimSequence == new Name("Spray") && self.AnimFrame >= self.AcidSpitStartFrame && self.AnimFrame <= self.AcidSpitEndFrame)
                {
                    self.AcidSpitTimeSinceLastSpit += dtime;
                    if (self.AcidSpitTimeSinceLastSpit >= self.AcidSpitPeriod)
                    {
                        while (self.AcidSpitTimeSinceLastSpit >= self.AcidSpitPeriod) self.AcidSpitTimeSinceLastSpit -= self.AcidSpitPeriod;
                        self.CastSpitSpell(true, true);
                    }
                }
                self.DesiredRotation.Yaw = (int)self.DegreeRotToHarry(true);
            }

            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => true;
            public override bool ShouldDodgeSpell(Basilisk self) => false;

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.AcidSpitStartFrame = 18.0f / 61.0f;
                        self.AcidSpitEndFrame = 53.0f / 61.0f;
                        self.AcidSpitChaseHarryYawStart = (self.Victim.Location - self.Location).Rotation().Yaw - self.AcidSpitChaseHarryYawSpread / 2f;
                        self.LoopAnim(new Name("Spray"), 0.75f, 0.5f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.PlayAnim(new Name("GoBack"), 1.0f, 0.5f);
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.SetAttackTimer();
                        self.HideBasil();
                        self.GotoState(self.WaitingState);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateDodgeSpell_L / _R: lean, then stateDodgeSpell.</summary>
        public partial class stateDodgeSpell_L
        {
            public override bool ShouldDodgeSpell(Basilisk self) => false;
            public override void SaveCurrentStateName(Basilisk self) { }
            public override void BeginState(Actor a) { a.PlayAnim(new Name("LeanLeft"), 1.0f, 0.5f); a.GotoState("stateDodgeSpell"); }
        }

        public partial class stateDodgeSpell_R
        {
            public override bool ShouldDodgeSpell(Basilisk self) => false;
            public override void SaveCurrentStateName(Basilisk self) { }
            public override void BeginState(Actor a) { a.PlayAnim(new Name("LeanRight"), 1.0f, 0.5f); a.GotoState("stateDodgeSpell"); }
        }

        /// <summary>state stateDodgeSpell: after the lean, one or two dodges (Rand(2)) send it back into the hole; else
        /// back to the saved state.</summary>
        public partial class stateDodgeSpell
        {
            public override bool ShouldDodgeSpell(Basilisk self) => false;
            public override void SaveCurrentStateName(Basilisk self) { }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.NumSpellsDodged++;
                        if (self.NumSpellsDodged >= 1 + self.Rand(2)) return GoBackAndWait(self, 0, 0.1f) == 1 ? 2 : Stop;
                        self.GotoState(self.StateNameSave);
                        return Stop;
                    case 2:
                        return GoBackAndWait(self, 1, 0.1f);
                }
                return Stop;
            }
        }

        /// <summary>Waits (Sleep 0.001 per tick) until ActualYaw reaches DesiredYaw: returns pc to repeat or -1 when done.</summary>
        static bool YawDone(Basilisk self) => self.ActualYaw == self.DesiredYaw;

        /// <summary>state stateSpaz (no transition into it in the shipped script): the head whips ±110° and back.</summary>
        public partial class stateSpaz
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                // steps: 0 setup; 1/2 first whip + wait; 3/4 second whip + wait; 5/6 back + wait
                switch (pc)
                {
                    case 0:
                        self.TempYawSave = self.ActualYaw;
                        self.PlayHissSound();
                        self.RotateTo(self.ActualYaw < 0f ? 110.0f : -110.0f, 0f, self.HeadSpazSpeed);
                        self.TempBool = self.ActualYaw < 0f;
                        goto case 1;
                    case 1:
                        self.Sleep(0.001f);
                        return 2;
                    case 2:
                        if (!YawDone(self)) goto case 1;
                        self.PlayHissSound();
                        self.RotateTo(self.TempBool ? -110.0f : 110.0f, 0f, self.HeadSpazSpeed);
                        goto case 3;
                    case 3:
                        self.Sleep(0.001f);
                        return 4;
                    case 4:
                        if (!YawDone(self)) goto case 3;
                        self.PlayHissSound();
                        self.RotateTo(self.TempYawSave, 0f, self.HeadSpazSpeed);
                        goto case 5;
                    case 5:
                        self.Sleep(0.001f);
                        return 6;
                    case 6:
                        if (!YawDone(self)) goto case 5;
                        self.SetAttackTimer();
                        self.AttackTimer /= 2f;
                        self.GotoState(self.WaitingState);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateEyeSpell (TweakSetting EyeBeam only): the eyes glow and power up; the head follows the
        /// chaser; then the beam. A hit (fewer than 3 attempts) → stateHitThenEyeSpell.</summary>
        public partial class stateEyeSpell
        {
            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;

            public override void BasilHitBySpell(Basilisk self, baseSpell spell, Vector HitLocation)
            {
                self.Global_BasilHitBySpell(spell, HitLocation);
                if (self.AttackAttemptCount < 3) self.GotoState("stateHitThenEyeSpell");
            }

            public override void BeginState(Actor a) => ((Basilisk)a).AttackAttemptCount++;

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.SnakeLoopAnim(new Name("stare"), 1.0f, 1.0f);
                        self.TempFloat = self.b1_EyeShootWarningStart;
                        self.EyeGlowL?.Glow(self.TempFloat);
                        self.EyeGlowR?.Glow(self.TempFloat);
                        int r = self.Rand(3);
                        self._BasiliskHeadColObj?.PlaySound(new ObjRef("HPSounds.Critters_sfx.Basilisk_eyes_powerup" + (r + 1)), SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius);
                        self.AttackTimer = self.TempFloat / 2f;
                        goto case 1;
                    case 1:
                        self.RotateTo(self.DegreeRotToActor(self.aEyeTarget), 0f, 40.0f);
                        goto case 2;
                    case 2:
                        self.Sleep(0.001f);
                        return 3;
                    case 3:
                        if (!YawDone(self)) goto case 2;
                        if (!(self.AttackTimer <= 0f)) goto case 1;
                        self.GotoState("stateEyeSpellFire");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateHitThenEyeSpell: in pain (the beam shrinking away); in lunge range attack, else stare again.</summary>
        public partial class stateHitThenEyeSpell
        {
            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;

            public override void Tick(Actor a, float dtime)
            {
                var self = (Basilisk)a;
                self.Global_Tick(dtime);
                if (self.EyeBeam1 == null) return;
                if (self.EyeBeam1.DrawScale > 0f)
                {
                    self.EyeBeam1.DrawScale -= 0.666f * dtime;
                    if (self.EyeBeam2 != null) self.EyeBeam2.DrawScale -= 0.666f * dtime;
                    if (self.EyeBeam1.DrawScale <= 0f) self.StopEyeGlow();
                }
                if (self.EyeBeam1 == null) return;
                self.EyeBeam1.SetLocation(self.BonePos(new Name("Bone144")));
                self.EyeBeam2?.SetLocation(self.BonePos(new Name("Bone118")));
                self.EyeBeam1.SetRotation(self._BasiliskHeadColObj.Rotation);
                self.EyeBeam2?.SetRotation(self._BasiliskHeadColObj.Rotation);
            }

            public override void EndState(Actor a) => ((Basilisk)a).StopEyeGlow();

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.EyeGlowL?.Glow(0f);
                        self.EyeGlowR?.Glow(0f);
                        self.SnakePlayAnim(new Name("InPain"), 0.75f, 1.0f);
                        self.PlayerHarry.ShakeView(1.5f, 100.0f, 100.0f);
                        self._BasiliskHeadColObj?.PlaySound(ScreamDeath, SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius, self.RandRange(0.9f, 1.1f));
                        goto case 1;
                    case 1:
                        self.Sleep(1E-05f);
                        return 2;
                    case 2:
                        if (self._AnimChannel != null && !self._AnimChannel.bAnimDone) goto case 1;
                        if (VSize2D(self.Victim.Location - self.Location) < self.HeadAttackFarthest + 20f)
                        {
                            self.bGotHitDuringWarmUp = false;
                            self.AttackAttemptCount = 0;
                            self.StopEyeGlow();
                            self.GotoState("stateAttack");
                            return Stop;
                        }
                        self.GotoState("stateEyeSpell");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateEyeSpellFire: the two eye beams grow (0.5 s) from the eye bones toward the chaser; Harry in a
        /// beam is hurt (BeamDamage, at most every 0.5 s); the head follows the chaser; in lunge range attack.</summary>
        public partial class stateEyeSpellFire
        {
            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;

            public override void BasilHitBySpell(Basilisk self, baseSpell spell, Vector HitLocation)
            {
                self.Global_BasilHitBySpell(spell, HitLocation);
                if (self.AttackAttemptCount < 3) self.GotoState("stateHitThenEyeSpell");
            }

            public override void Tick(Actor a, float dtime)
            {
                var self = (Basilisk)a;
                self.Global_Tick(dtime);
                if (self.EyeBeam1 == null) return;
                self.BeamHurtHarryTimer += dtime;
                if (self.BeamGrowTime < self.BeamGrowTimeSpan)
                {
                    self.BeamGrowTime += dtime;
                    if (self.BeamGrowTime >= self.BeamGrowTimeSpan) self.BeamGrowTime = self.BeamGrowTimeSpan;
                    self.EyeBeam1.DrawScale = 2.0f * self.BeamGrowTime / self.BeamGrowTimeSpan;
                    if (self.EyeBeam2 != null) self.EyeBeam2.DrawScale = self.EyeBeam1.DrawScale;
                }
                self.EyeBeam1.SetLocation(self.BonePos(new Name("Bone144")));
                self.EyeBeam2?.SetLocation(self.BonePos(new Name("Bone118")));
                var R = (self.aEyeTarget.Location - self.EyeBeam1.Location).Rotation();
                self.EyeBeam1.SetRotation(R);
                self.EyeBeam2?.SetRotation(R);
                if (self.BeamHurtHarryTimer > 0.5f)
                {
                    var h = self.PlayerHarry;
                    bool bHarryInfrontOfBeamEnd = false;
                    float D = VSize(h.Location - self.EyeBeam1.Location);
                    D = D / self.BeamLength * h.CollisionRadius;
                    var N = R.Vector();
                    var V = Vector.Cross(h.Location - self.EyeBeam1.Location, N);
                    if (Vector.Dot(N, h.Location - N * self.BeamLength * self.EyeBeam1.DrawScale) < 0f) bHarryInfrontOfBeamEnd = true;
                    if (VSize(V) < D && bHarryInfrontOfBeamEnd)
                    {
                        h.TakeDamage((int)self.BeamDamage, self, h.Location, Vector.Zero, Name.None);
                        self.BeamHurtHarryTimer = 0f;
                    }
                    else if (self.EyeBeam2 != null)
                    {
                        V = Vector.Cross(h.Location - self.EyeBeam2.Location, N);
                        if (VSize(V) < D && bHarryInfrontOfBeamEnd)
                        {
                            h.TakeDamage((int)self.BeamDamage, self, h.Location, Vector.Zero, Name.None);
                            self.BeamHurtHarryTimer = 0f;
                        }
                    }
                }
            }

            public override void EndState(Actor a) => ((Basilisk)a)._BasiliskHeadColObj?.StopSound(EyeBeamLoop, SoundSlot.Interact);

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.RotateTo(self.DegreeRotToActor(self.aEyeTarget), 0f, 40.0f);
                        self.EyeBeam1 = self.Spawn(typeof(SnakeBeam), self, default, self.BonePos(new Name("Bone144"))) as SnakeBeam;
                        if (self.EyeBeam1 != null) self.EyeBeam1.DrawScale = 0f;
                        self.EyeBeam2 = self.Spawn(typeof(SnakeBeam), self, default, self.BonePos(new Name("Bone118"))) as SnakeBeam;
                        if (self.EyeBeam2 != null) self.EyeBeam2.DrawScale = 0f;
                        self.BeamGrowTime = 0.01f;
                        self.BeamGrowTimeSpan = 0.5f;
                        self.BeamLife = 0f;
                        self.BeamHurtHarryTimer = 10000.0f;
                        self._BasiliskHeadColObj?.PlaySound(EyeBeamLoop, SoundSlot.Interact, self.BasilSoundVolume, false, self.BasilSoundRadius);
                        goto case 1;
                    case 1:
                        self.SetAttackTimer();
                        goto case 2;
                    case 2:
                        self.RotateTo(self.DegreeRotToActor(self.aEyeTarget), 0f, 40.0f);
                        goto case 3;
                    case 3:
                        self.Sleep(0.001f);
                        return 4;
                    case 4:
                        if (!YawDone(self)) goto case 3;
                        if (!(self.AttackTimer <= 0f)) goto case 2;
                        if (VSize2D(self.Victim.Location - self.Location) < self.HeadAttackFarthest + 20f)
                        {
                            self.bGotHitDuringWarmUp = false;
                            self.AttackAttemptCount = 0;
                            self.StopEyeGlow();
                            self.GotoState("stateAttack");
                            return Stop;
                        }
                        goto case 1;   // until (false)
                }
                return Stop;
            }
        }

        /// <summary>state stateAttack (first battle): the head to Harry (1 s), the 'Taunt' roar on the head channel (faster
        /// the healthier: b1_HeadRoarAnimRate_Start..End), a roar and a shake after 0.2 s; then the lunge. A strong hit
        /// in the first two attempts → stateHitThenAttack.</summary>
        public partial class stateAttack
        {
            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;

            public override void BasilHitBySpell(Basilisk self, baseSpell spell, Vector HitLocation)
            {
                self.Global_BasilHitBySpell(spell, HitLocation);
                if (spell.Damage >= self.MinDamageToBotherBasil && self.AttackAttemptCount < 2)
                {
                    self.bGotHitDuringWarmUp = true;
                    self.GotoState("stateHitThenAttack");
                }
            }

            public override void BeginState(Actor a) => ((Basilisk)a).AttackAttemptCount++;

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.RotateToHarry(1.0f);
                        self.TempFloat = self.b1_HeadRoarAnimRate_Start + (self.b1_HeadRoarAnimRate_End - self.b1_HeadRoarAnimRate_Start) * (1.0f - self.Health / 100.0f);
                        self.SnakePlayAnim(new Name("Taunt"), self.TempFloat, 2.0f);
                        self.Sleep(0.2f);
                        return 1;
                    case 1:
                        self._BasiliskHeadColObj?.PlaySound(new ObjRef("HPSounds.Critters_sfx.Basilisk_roar"), SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius, self.RandRange(0.9f, 1.1f));
                        self.PlayerHarry.ShakeView(1.5f, 50.0f, 50.0f);
                        goto case 2;
                    case 2:
                        self.Sleep(1E-05f);
                        return 3;
                    case 3:
                        if (self._AnimChannel != null && !self._AnimChannel.bAnimDone) goto case 2;
                        self.GotoState("stateAttackLunge");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateHitThenAttack: in pain on the head channel, a shake and a scream; then the lunge.</summary>
        public partial class stateHitThenAttack
        {
            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.SnakePlayAnim(new Name("InPain"), 0.75f, 1.0f);
                        self.PlayerHarry.ShakeView(1.5f, 75.0f, 75.0f);
                        self._BasiliskHeadColObj?.PlaySound(ScreamDeath, SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius, self.RandRange(0.9f, 1.1f));
                        goto case 1;
                    case 1:
                        self.Sleep(1E-05f);
                        return 2;
                    case 2:
                        if (self._AnimChannel != null && !self._AnimChannel.bAnimDone) goto case 1;
                        self.GotoState("stateAttackLunge");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateAttackLunge: the lunge at Harry (after a warm-up hit while not hit idle: turned to miss;
        /// else at him, re-aimed 0.2 s in), lunge_N by distance, a shake and the attack sound; the attack timer; waiting.</summary>
        public partial class stateAttackLunge
        {
            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        if (self.bGotHitDuringWarmUp && !self.bGotHitDuringIdle)
                        {
                            self.RotateTo(self.DegreeRotToHarry() + self.DegRotAwayFromHarry(true), 0.2f);
                            self.PlayLungeAnim();
                            self.PlayerHarry.ShakeView(0.5f, 50.0f, 50.0f);
                            self.PlayLungeSound();
                            goto case 2;
                        }
                        self.RotateToHarry(0.2f);
                        self.PlayLungeAnim();
                        self.PlayerHarry.ShakeView(0.5f, 50.0f, 50.0f);
                        self.PlayLungeSound();
                        self.Sleep(0.2f);
                        return 1;
                    case 1:
                        self.RotateToHarry(0.2f);
                        goto case 2;
                    case 2:
                        self.Sleep(1E-05f);
                        return 3;
                    case 3:
                        if (self._AnimChannel != null && !self._AnimChannel.bAnimDone) goto case 2;
                        self.SetAttackTimer();
                        self.GotoState(self.WaitingState);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state statePodiumAttack (no transition into it in the shipped script).</summary>
        public partial class statePodiumAttack
        {
            public override void BeginState(Actor a)
            {
                var self = (Basilisk)a;
                self.SnakePlayAnim(new Name(self.DegreeRotToHarry() < 0f ? "LungeRight" : "LungeLeft"), self.HeadAttackAnimRate, 0.2f);
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                if (pc == 0) { self.Sleep(2.0f); return 1; }
                self.GotoState(self.WaitingState);
                return Stop;
            }
        }

        /// <summary>state stateHit: second battle → stateHit_2_; first: in pain, the scream and a shake, the head knocked
        /// 20° and wobbling (40° × −0.65 each until under 1.125°); then BasilNextState.</summary>
        public partial class stateHit
        {
            public override void BeginState(Actor a)
            {
                var self = (Basilisk)a;
                if (self.bDidFirstBattle) self.GotoState("stateHit_2_");
            }

            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                switch (pc)
                {
                    case 0:
                        self.AnimFrame = 0f;
                        self.SnakePlayAnim(new Name("InPain"), 0.75f, 1.0f);
                        self._BasiliskHeadColObj?.PlaySound(ScreamDeath, SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius, self.RandRange(0.9f, 1.1f));
                        self.PlayerHarry.ShakeView(1.5f, 50.0f, 50.0f);
                        self.RotateTo(self.ActualYaw - 20f, 0f, 160.0f);
                        goto case 1;
                    case 1:
                        self.Sleep(0.001f);
                        return 2;
                    case 2:
                        if (!YawDone(self)) goto case 1;
                        self.TempFloat = 40.0f;
                        goto case 3;
                    case 3:
                        if (!(Abs(self.TempFloat) > 1.125f)) goto case 5;
                        self.RotateTo(self.ActualYaw + self.TempFloat, 0.1f);
                        goto case 4;
                    case 4:
                        self.Sleep(0.001f);
                        return 6;
                    case 6:
                        if (!YawDone(self)) goto case 4;
                        self.TempFloat *= -0.65f;
                        goto case 3;
                    case 5:
                        self.Sleep(1E-05f);
                        return 7;
                    case 7:
                        if (self._AnimChannel != null && !self._AnimChannel.bAnimDone) goto case 5;
                        self.GotoState(self.BasilNextState);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateHit_2_: three cries, 'React' and a big shake; meanwhile (1 in 12 per tick) a spit along a
        /// jerked head; then (if hit coming out) attack, else BasilNextState.</summary>
        public partial class stateHit_2_
        {
            public override void Tick(Actor a, float dtime)
            {
                var self = (Basilisk)a;
                self.Global_Tick(dtime);
                if (self.Rand(12) == 0)
                {
                    self.DesiredRotation.Yaw += (self.Rand(2) * 2 - 1) * 4000;
                    self.CastSpitSpell(false);
                }
            }

            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;
            public override bool ShouldDodgeSpell(Basilisk self) => false;

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                var head = self._BasiliskHeadColObj;
                switch (pc)
                {
                    case 0:
                        head?.PlaySound(new ObjRef("HPSounds.Critters_sfx.imp_ouch_02"), SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius, 0.3333f);
                        head?.PlaySound(new ObjRef("HPSounds.Critters_sfx.SPI_medium_Hiss2"), SoundSlot.None, self.BasilSoundVolume, false, self.BasilSoundRadius);
                        head?.PlaySound(ScreamDeath, SoundSlot.Talk, self.BasilSoundVolume, false, self.BasilSoundRadius);
                        self.PlayAnim(new Name("React"), 1.0f, 2.0f);
                        self.PlayerHarry.ShakeView(2.0f, 125.0f, 125.0f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        if (self.bAttackAfterBeingHit)
                        {
                            self.bAttackAfterBeingHit = false;
                            self.GotoState("stateAttackFromHole");
                            return Stop;
                        }
                        self.GotoState(self.BasilNextState);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateRetreat: 'GoBack', hidden, waiting.</summary>
        public partial class stateRetreat
        {
            public override bool ShouldDodgeSpell(Basilisk self) => false;
            public override bool BasilAcksHit(Basilisk self, baseSpell spell) => false;
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Basilisk)a;
                if (pc == 0)
                {
                    self.PlayAnim(new Name("GoBack"), 1.0f, 0.3f);
                    self.FinishAnim();
                    return 1;
                }
                self.HideBasil();
                self.GotoState(self.WaitingState);
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.BasiliskAnimChannel (the head channel: its end and hiss notifies go to the Basilisk).</summary>
    public partial class BasiliskAnimChannel
    {
        /// <summary>The channel's root bone (CreateAnimChannel's RootBone; native data, not a script variable).</summary>
        public Name RootBoneName;   // in the snapshot: the hand coords read it (H2.12: Duel maps round trip)

        public virtual void _SetOwner(Actor o)
        {
            SetOwner(o);
            Basil = o as Basilisk;
        }

        public override void Global_AnimEnd()
        {
            bAnimDone = true;
            Basil?.RealAnimEnd();
        }

        public virtual void PlayHissSound() => Basil?.PlayHissSound();
    }

    /// <summary>Hand port of hgame.BasiliskSpell (the eye spell; only the eye-beam test path casts it).</summary>
    public partial class BasiliskSpell
    {
        public virtual void Init(Vector Dir, float DamageAmount, float InitialDrawScale, float EndDrawScale, float TravelDistance, float StartSpeed, float EndSpeed, int YawOffset)
        {
            SpellDamageAmount = DamageAmount;
            SpellInitialDrawScale = InitialDrawScale;
            SpellEndDrawScale = EndDrawScale;
            SpellTravelDistance = TravelDistance;
            SpellStartSpeed = StartSpeed;
            SpellEndSpeed = EndSpeed;
            vStartPos = Location;
            var R = Dir.Rotation();
            R.Yaw += YawOffset;
            SetRotation(R + new Rotator(-16384, 0, 0));
            Dir = R.Vector();
            vMoveDir = Dir;
            Velocity = vMoveDir * StartSpeed;
            DrawScale = InitialDrawScale;
            LifeSpan = 2.0f * TravelDistance / (StartSpeed + EndSpeed);
            MakeSpellFX(typeof(HPParticle.avifors_wand), RandRange(0.75f, 1.5f));
            MakeSpellFX(typeof(HPParticle.DeathTorch));
            MakeSpellFX(typeof(HPParticle.Aloh_Fly), RandRange(0.15f, 0.35f));
            RepositionSpellFXs();
        }

        public virtual void MakeSpellFX(Type FX, float Scale = default)
        {
            if (NumSpellFX >= 12) return;
            var fx = FancySpawn(FX) as Engine.ParticleFX;
            SpellFX[NumSpellFX] = fx;
            fx?.SetRotation(Rotation);
            SpellFXOffset[NumSpellFX] = BasilDefaults.VRand(this);
            if (Scale > 0f && fx != null)
            {
                fx.SourceWidth.Base *= Scale; fx.SourceWidth.Rand *= Scale;
                fx.SourceHeight.Base *= Scale; fx.SourceHeight.Rand *= Scale;
                fx.SourceDepth.Base *= Scale; fx.SourceDepth.Rand *= Scale;
                fx.SizeWidth.Base *= Scale; fx.SizeWidth.Rand *= Scale;
                fx.SizeLength.Base *= Scale; fx.SizeLength.Rand *= Scale;
            }
            NumSpellFX++;
        }

        public virtual void RepositionSpellFXs()
        {
            for (int Count = 0; Count < 12; Count++)
            {
                if (SpellFX[Count] == null) break;
                SpellFX[Count].SetLocation(Location + SpellFXOffset[Count] * fCollisionSize * DrawScale);
            }
        }

        /// <summary>hgame.BasiliskSpell.Tick (no Super): speed and size by the distance travelled; active, Harry's eyes
        /// within reach are hurt (Damage).</summary>
        public override void Global_Tick(float dtime)
        {
            float D = VSize(Location - vStartPos);
            Velocity = vMoveDir * ((SpellEndSpeed - SpellStartSpeed) * D / SpellTravelDistance + SpellStartSpeed);
            DrawScale = (SpellEndDrawScale - SpellInitialDrawScale) * D / SpellTravelDistance + SpellInitialDrawScale;
            if (bActive && Level.PlayerHarryActor is harry H)
            {
                D = H.CollisionRadius + fCollisionSize * DrawScale;
                if (VSize(H.Location + new Vector(0f, 0f, H.BaseEyeHeight) - Location) < D)
                    PlayerHarry.TakeDamage(Damage, this, Location, Vector.Zero, new Name("BasiliskSpell"));
            }
            RepositionSpellFXs();
        }

        public override void Global_Touch(Actor Other)
        {
            if (Other is HPawn || Other is Projectile) return;
            if (Other.bBlockActors) Destroy();
        }

        public override void Global_Bump(Actor Other) => Touch(Other);

        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            for (int Count = 0; Count < 12; Count++) (SpellFX[Count] as Engine.ParticleFX)?.Shutdown();
        }
    }

    /// <summary>Hand port of hgame.spellAcidSpit (the Basilisk's acid: falls, bounces off walls above the floor, leaves a
    /// pool on the floor; hurts Harry iDamage).</summary>
    public partial class spellAcidSpit
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            InitSpell(null, null);
        }

        public override void Global_BeginEvent() { }
        public override void Global_EndEvent() { }
        public override void Global_KilledBy(Pawn EventInstigator) { }
        public override void OnSpellShutdown() { }

        /// <summary>hgame.spellAcidSpit.HitWall: more than 10 uu above the floor it bounces (a quarter of the speed, at
        /// least 100); on the floor a pool (random yaw; faster shrinking if asked) and gone.</summary>
        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            if (Location.Z - CollisionHeight / 2f - FloorZ > 10f)
            {
                Velocity = MirrorVectorByNormal(Velocity, HitNormal);
                Velocity *= 0.25f;
                if (VSize(Velocity) < 100f) Velocity *= 100f / VSize(Velocity);
            }
            else
            {
                if (bSpawnPool)
                {
                    var A = Spawn(typeof(AcidSpitPool)) as AcidSpitPool;
                    var R = new Rotator(0, Rand(65536), 0);
                    if (A != null)
                    {
                        A.SetRotation(R);
                        if (fPoolShrinkTimeMult > 0f) A.fShrinkTime *= fPoolShrinkTimeMult;
                    }
                }
                Destroy();
            }
        }

        /// <summary>hgame.spellAcidSpit.ProcessTouch: Harry (while harmful) is hurt and the spit gone; else baseSpell's.</summary>
        public override void Global_ProcessTouch(Actor Other, Vector HitLocation)
        {
            if (Other is harry hit && iDamage > 0)
            {
                // Not the original (co-op, O2 round 3): the Harry it hit (the original: PlayerHarry, the only one).
                hit.TakeDamage(iDamage, null, Location, Vector.Zero, new Name("AcidHit"));
                CreateHitEffects(Other, HitLocation);
                Destroy();
                return;
            }
            base.Global_ProcessTouch(Other, HitLocation);
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a) => a.Velocity = a.Rotation.Vector() * ((spellAcidSpit)a).Speed;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (spellAcidSpit)a;
                self.Global_Tick(DeltaTime);
                if (self.bDeleteMe) return;
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>Hand port of hgame.SnakeVenomPool (and AcidSpitPool: defaults only): grows, then shrinks away; Harry
    /// standing in it is hurt every fDamageTimer.</summary>
    public partial class SnakeVenomPool
    {
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (!bInCurrentGameState)
            {
                bHidden = true;
                SetCollision(false, false, false);
                return;
            }
            SetCollision(true, false, false);
            SetTimer(fDamageTimer, true);
            if (InitialState == new Name("stateHiding"))
            {
                DrawScale = 0f;
                bHidden = true;
            }
            fShrinkTime *= RandRange(0.8f, 1.2f);
            fGrowTime *= RandRange(0.8f, 1.2f);
            if (FRand() > 0.75f)
            {
                string[] n = { "01E", "05E", "04E", "03E", "02E", "06E" };
                int r = Rand(6);
                float vol = RandRange(0.3f, 0.6f), pitch = RandRange(0.8f, 1.2f);
                PlaySound(new ObjRef("HPSounds.Adv11_COS.ss_COS_venomland_" + n[r]), SoundSlot.Misc, vol, false, null, pitch);
            }
        }

        /// <summary>hgame.SnakeVenomPool.GetDefaultDrawScale: the class default.</summary>
        public virtual float GetDefaultDrawScale() => DefaultDrawScale(GetType());

        static readonly Dictionary<Type, float> _defScale = new Dictionary<Type, float>();
        static float DefaultDrawScale(Type t)
        {
            lock (_defScale) { if (!_defScale.TryGetValue(t, out var s)) _defScale[t] = s = ((Actor)Activator.CreateInstance(t)).DrawScale; return s; }
        }

        public virtual void UpdateFX() { }

        /// <summary>hgame.SnakeVenomPool.Timer: Harry inside the (scaled) pool is hurt iDamage.</summary>
        public override void Global_Timer()
        {
            if (PlayerHarry == null) return;
            // Not the original (co-op, O2 round 3): every active party Harry in the pool (the original: PlayerHarry only).
            foreach (var h in AllActors<harry>())
            {
                if (h != PlayerHarry && (h.PlayerIndex < 1 || !World.IsActivePartyMember(h))) continue;
                if (VSize2D(h.Location - Location) < h.CollisionRadius + CollisionRadius * DrawScale && Abs(h.Location.Z - Location.Z) < h.CollisionHeight + CollisionHeight && iDamage > 0)
                    h.TakeDamage(iDamage, this, Location, Vector.Zero, new Name("Ectoplasma"));
            }
        }

        public partial class stateGrowing
        {
            public override void BeginState(Actor a)
            {
                var self = (SnakeVenomPool)a;
                self.DrawScale = 0f;
                self.bCollideWorld = true;
                self.fTimeSpent = 0f;
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SnakeVenomPool)a;
                if (self.DrawScale < self.GetDefaultDrawScale())
                {
                    self.fTimeSpent += DeltaTime;
                    self.DrawScale = self.fTimeSpent / self.fGrowTime * self.GetDefaultDrawScale();
                    if (self.DrawScale >= self.GetDefaultDrawScale())
                    {
                        self.DrawScale = self.GetDefaultDrawScale();
                        self.GotoState("stateShrinking");
                    }
                    self.UpdateFX();
                }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                a.LoopAnim(a.AnimSequence);
                a.AnimFrame = a.RandRange(0f, 0.9f);
                return StateNode.Stop;
            }
        }

        public partial class stateShrinking
        {
            public override void BeginState(Actor a) => ((SnakeVenomPool)a).fTimeSpent = 0f;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SnakeVenomPool)a;
                self.fTimeSpent += DeltaTime;
                if (self.fTimeSpent >= self.fShrinkTime) self.Destroy();
                else
                {
                    self.DrawScale = (self.fShrinkTime - self.fTimeSpent) / self.fShrinkTime * self.GetDefaultDrawScale();
                    self.UpdateFX();
                }
            }
        }
    }

    /// <summary>Hand port of hgame.CHGrate (the floor grates over the Basilisk's holes).</summary>
    public partial class CHGrate
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("OpenUp");

        public override void Global_OnEvent(Name EventName)
        {
            base.Global_OnEvent(EventName);
            if (EventName == new Name("rattle")) GotoState("rattle");
        }

        /// <summary>state OpenUp: no collision, turned by FlyOffYawOffset, 'PopOut'; the landing clank 25/30 s later.</summary>
        public partial class OpenUp
        {
            public override void AlterRotation(CHGrate self)
            {
                var R = self.Rotation;
                R.Yaw += self.FlyOffYawOffset;
                self.SetRotation(R);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (CHGrate)a;
                if (pc == 0)
                {
                    self.SetCollision(false, false, false);
                    self.AlterRotation();
                    self.PlayAnim(new Name("PopOut"));
                    self.Sleep(25.0f / 30.0f);
                    return 1;
                }
                if (pc == 1) self.PlaySound(new ObjRef("HPSounds.Adv11_COS.floor_grate_landing"), SoundSlot.None, null, false, 1000000.0f, self.RandRange(0.8f, 1.2f));
                return StateNode.Stop;
            }
        }

        /// <summary>state rattle: 'rattle', then 'Idle' (tween 0.4); Idle.</summary>
        public partial class rattle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                if (pc == 0)
                {
                    a.PlayAnim(new Name("rattle"));
                    a.FinishAnim();
                    return 1;
                }
                a.PlayAnim(new Name("Idle"), 1f, 0.4f);
                a.GotoState("Idle");
                return StateNode.Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.SnakeHead (Adv12Chamber's corridor: the serpent heads shoot fireballs while triggered).</summary>
    public partial class SnakeHead
    {
        /// <summary>hgame.SnakeHead.PostBeginPlay (no Super call): shoots from the nearest TorchFire03 (which is removed);
        /// an unset first delay is 1.2–1.5 s.</summary>
        public override void Global_PostBeginPlay()
        {
            Actor aClosest = null;
            float fClosest = 1000000.0f;
            foreach (var A in AllActors<HPParticle.TorchFire03>())
            {
                float f = VSize(A.Location - Location);
                if (f < fClosest) { fClosest = f; aClosest = A; }
            }
            vShootLocation = aClosest != null ? aClosest.Location : Vector.Zero;   // Accessed None reads zero
            aClosest?.Destroy();
            if (TimeToNextShot[0] == 0f) TimeToNextShot[0] = RandRange(1.2f, 1.5f);
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState(IsInState("stateShooting") ? "stateIdle" : "stateShooting");

        /// <summary>hgame.SnakeHead.SpawnFireBall: a spellSnakeHeadFire from the torch place along the head; one of three
        /// flame sounds if bPlayFlameSound.</summary>
        public virtual void SpawnFireBall()
        {
            var A = Spawn(typeof(spellSnakeHeadFire), null, default, vShootLocation, Rotation) as spellSnakeHeadFire;
            if (bPlayFlameSound)
            {
                int r = Rand(3);
                A?.PlaySound(new ObjRef("HPSounds.Adv11_COS.flame_shoot" + (r + 1)), SoundSlot.Misc, 0.666f);
            }
        }

        /// <summary>state stateShooting: after InitialDelayTime, a fireball every TimeToNextShot[i] (the list repeats at its
        /// first zero), all times divided by SpeedScalar.</summary>
        public partial class stateShooting
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (SnakeHead)a;
                switch (pc)
                {
                    case 0:
                        self.TimingStage = 0;
                        self.Sleep(self.InitialDelayTime / self.SpeedScalar);
                        return 1;
                    case 1:
                        self.Sleep(self.TimeToNextShot[self.TimingStage] / self.SpeedScalar);
                        return 2;
                    case 2:
                        self.SpawnFireBall();
                        self.TimingStage++;
                        if (self.TimingStage >= 20 || self.TimeToNextShot[self.TimingStage] == 0f) self.TimingStage = 0;
                        goto case 1;
                }
                return StateNode.Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.spellSnakeHeadFire (the serpent heads' fireball: hurts Harry Damage).</summary>
    public partial class spellSnakeHeadFire
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            InitSpell(null, null);
        }

        public override void Global_BeginEvent() { }
        public override void Global_EndEvent() { }
        public override void Global_KilledBy(Pawn EventInstigator) { }
        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation) => ((HPawn)aHit).HandleSpellFlipendo(this, vHitLocation);

        public partial class StateFlying
        {
            public override void BeginState(Actor a) => a.Velocity = a.Rotation.Vector() * ((spellSnakeHeadFire)a).Speed;

            /// <summary>StateFlying.ProcessTouch: not its instigator, only blocking actors; Harry is hurt; gone.</summary>
            public override void ProcessTouch(baseSpell s, Actor Other, Vector HitLocation)
            {
                var self = (spellSnakeHeadFire)s;
                if (Other is Pawn p && p == self.Instigator) return;
                if (!Other.bBlockActors) return;
                if (Other is harry)
                {
                    Other.TakeDamage((int)self.Damage, self.Instigator, Vector.Zero, Vector.Zero, Name.None);
                    self.CreateHitEffects(Other, HitLocation);
                }
                self.OnSpellShutdown();
                self.Destroy();
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (spellSnakeHeadFire)a;
                self.Global_Tick(DeltaTime);
                if (self.bDeleteMe) return;
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) => StateNode.Stop;
        }
    }

    /// <summary>Hand port of hgame.ActorChaser (the eye beam's target: accelerates toward its owner, damped, capped).</summary>
    public partial class ActorChaser
    {
        public new partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                a.Acceleration = Vector.Zero;
                a.Velocity = Vector.Zero;
                return StateNode.Stop;
            }
        }

        public partial class stateChase
        {
            public override void Tick(Actor a, float dtime)
            {
                var self = (ActorChaser)a;
                self.Global_Tick(dtime);
                if (self.Owner == null) return;   // Accessed None
                self.Acceleration = Normal(self.Owner.Location - self.Location) * self.AccelRate;
                self.Acceleration += -self.Velocity * 0.5f;
                self.Velocity += self.Acceleration * dtime;
                float f = VSize(self.Velocity);
                if (f > self.AirSpeed) self.Velocity *= self.AirSpeed / f;
                self.SetLocation(self.Location + self.Velocity * dtime);
            }
        }
    }

    /// <summary>Hand port of hgame.Fawkes.PlayWingFlap (the fly animation's notify).</summary>
    public partial class Fawkes
    {
        public virtual void PlayWingFlap() => PlaySound(new ObjRef("HPSounds.Critters_sfx.Fawkes_wing_flap"), SoundSlot.Misc, null, false, null, RandRange(0.8f, 1.0f));
    }

    /// <summary>Hand port of hgame.spellSwordFire (the sword of Gryffindor's fire: damage and size by the charge).</summary>
    public partial class spellSwordFire
    {
        public override void Global_BeginEvent() { }
        public override void Global_EndEvent() { }
        public override void Global_KilledBy(Pawn EventInstigator) { }
        public override void OnSpellShutdown() { }
        public override void PlayIncantationSound(Actor Instigator) { }

        /// <summary>hgame.spellSwordFire.OnSpellHitWall: the debug "MelanieSword" (bMSword) thumps and shakes; baseSpell's.</summary>
        public override bool Global_OnSpellHitWall(Actor aWall, Vector HitNormal)
        {
            if (Level.PlayerHarryActor is harry h && h.bMSword)
            {
                h.PlaySound(new ObjRef("HPSounds.Adv1Willow.Big_whomp2"), SoundSlot.None, RandRange(1.0f, 1.5f), false, 500.0f, RandRange(0.5f, 1.0f));
                Spawn(typeof(HPParticle.DustCloud05_lrg), this, default, Location);
                h.ShakeView(1.0f, 150.0f, 150.0f);
                h.AutoHitAreaEffect(300.0f);
            }
            return base.Global_OnSpellHitWall(aWall, HitNormal);
        }

        /// <summary>hgame.spellSwordFire.OnSpellHitHPawn: (bMSword: the pawn blown away) the Basilisk's collision objects and
        /// blocking pawns stop it; others let it pass.</summary>
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation)
        {
            if (Level.PlayerHarryActor is harry h && h.bMSword)
            {
                aHit.Spawn(typeof(HPParticle.ChessExplo));
                aHit.Spawn(typeof(HPParticle.CloudPuffs), null, default, null, new Rotator(0, 8000, 0));
                aHit.Spawn(typeof(HPParticle.DobbyBurst));
                aHit.Spawn(typeof(HPParticle.DustCloud04_med));
                aHit.Spawn(typeof(HPParticle.Verd_hit));
                aHit.PlaySound(new ObjRef("HPSounds.Magic_sfx.Dueling_EXP_smack"), SoundSlot.None, null, false, null, RandRange(0.7f, 1.2f));
                aHit.PlaySound(new ObjRef("HPSounds.Magic_sfx.health_boost1"), SoundSlot.None, null, false, null, RandRange(0.7f, 1.2f));
                aHit.PlaySound(new ObjRef("HPSounds.Magic_sfx.pickup_wig_bark"), SoundSlot.None, null, false, null, RandRange(0.7f, 1.2f));
                aHit.Destroy();
                CreateHitEffects(aHit, vHitLocation);
                return false;
            }
            if (aHit is GenericColObj) return true;
            if (!aHit.bBlockActors) return false;
            return true;
        }

        /// <summary>hgame.spellSwordFire.DamagePercent: damage fNormalDamage..fFullDamage by the charge; the fly particles
        /// scaled (presentation); one of three shoot sounds.</summary>
        public virtual void DamagePercent(float Scale)
        {
            Damage = fNormalDamage + (fFullDamage - fNormalDamage) * Scale;
            float scale2 = fNormalScale + (fFullScale - fNormalScale) * Scale;
            var fx = fxFlyParticleEffect;
            if (fx != null)
            {
                var d = (Engine.ParticleFX)Activator.CreateInstance(fx.GetType());   // Default.*
                fx.SizeWidth.Base = d.SizeWidth.Base * scale2;
                fx.SizeLength.Base = d.SizeLength.Base * scale2;
                fx.ParticlesPerSec.Base = d.ParticlesPerSec.Base * scale2;
                fx.SourceHeight.Base = d.SourceHeight.Base * scale2;
                fx.SourceWidth.Base = d.SourceWidth.Base * scale2;
                fx.SourceDepth.Base = d.SourceDepth.Base * scale2;
            }
            if (Scale < 0.333f) PlaySound(new ObjRef("HPSounds.Magic_sfx.sword_shoot"), SoundSlot.Interact);
            else if (Scale < 0.667f) PlaySound(new ObjRef("HPSounds.Magic_sfx.sword_shoot_big"), SoundSlot.Interact);
            else PlaySound(new ObjRef("HPSounds.Magic_sfx.sword_shoot_biggest"), SoundSlot.Interact);
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a) => a.Velocity = a.Rotation.Vector() * ((spellSwordFire)a).Speed;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (spellSwordFire)a;
                self.Global_Tick(DeltaTime);
                if (self.bDeleteMe) return;
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    public partial class harry
    {
        /// <summary>hgame.harry.ToggleUseSword: the sword on/off (anim set SWORD/MAIN), the wand's mesh with it.</summary>
        public virtual void ToggleUseSword()
        {
            bHarryUsingSword = !bHarryUsingSword;
            HarryAnimSet = bHarryUsingSword ? enumHarryAnimSet.HARRY_ANIM_SET_SWORD : enumHarryAnimSet.HARRY_ANIM_SET_MAIN;
            (Weapon as baseWand)?.ToggleUseSword();
        }

        /// <summary>hgame.harry.GetSwordFireTargetLoc: the boss's target location.</summary>
        public virtual Vector GetSwordFireTargetLoc() => ((baseBoss)BossTarget).GetTargetLocation();
    }

    public partial class baseWand
    {
        /// <summary>hgame.baseWand.ToggleUseSword: wand ↔ sword mesh; both particle sets off.</summary>
        public virtual void ToggleUseSword()
        {
            bUsingSword = !bUsingSword;
            if (fxChargeParticles != null) fxChargeParticles.bEmit = false;   // EnableEmission(false)
            if (fxSwordParticles != null) fxSwordParticles.bEmit = false;
            Mesh = bUsingSword ? "HPModels.skGryf_SwordMesh" : "HPModels.WandMesh";
            ThirdPersonMesh = Mesh;
        }

        /// <summary>hgame.baseWand.Tick, the sword branch: the blade charges while its particles emit (up to
        /// fSwordFXTimeSpan; the full-charge loop sound at 1.9 s); the blade tip along the hand bone grows with it.</summary>
        internal void SwordTick(Pawn p, float fTimeDelta)
        {
            if (fxSwordParticles != null && fxSwordParticles.bEmit) fSwordFXTime += fTimeDelta;
            fSwordFXTime = Math.Min(fSwordFXTime, fSwordFXTimeSpan);
            if (fSwordFXTime >= 1.9f && fSwordFXTime - fTimeDelta < 1.9f) PlaySound(new ObjRef("HPSounds.Magic_sfx.sword_loop"), SoundSlot.Interact);
            float Scale = fSwordFXTime / fSwordFXTimeSpan;
            if (p is harry hh) hh.UpdateHandCoords();
            var WandEndPoint = p.WeaponLoc - Rot(new Vector(0f, 0f, fSwordLength * Scale), p.WeaponRot);
            fxSwordParticles?.SetLocation(WandEndPoint);
            ScaleParticles(fxSwordParticles, fSwordFXStartScale + (fSwordFXEndScale - fSwordFXStartScale) * Scale);
        }

        /// <summary>hgame.baseWand.ProjectileFire2, the sword branch: from the blade tip toward the spell cursor (the camera's
        /// direction when the cursor is at the origin; the hand's when asked).</summary>
        internal HP.Sim.Engine.Projectile SwordProjectileFire2(Type ProjClass, bool bUseWeaponForProjRot)
        {
            var p = (Pawn)Owner;
            var h = Owner as harry;
            h?.UpdateHandCoords();
            var vStart = p.WeaponLoc - Rot(new Vector(0f, 0f, fSwordLength * fSwordFXTime / fSwordFXTimeSpan), p.WeaponRot);
            Rotator R;
            if (bUseWeaponForProjRot) R = p.WeaponRot;
            else
            {
                var cursor = h?.SpellCursor;
                var vEnd = cursor?.Location ?? Vector.Zero;
                if (cursor != null && h.ModernActive)
                {
                    // Casting can run before the cursor ticks. Aim from the current crosshair trace.
                    cursor.UpdateCursor(true);
                    vEnd = cursor.vLOS_End;
                }
                R = vEnd == Vector.Zero ? (h?.Cam?.Rotation ?? p.Rotation) : (vEnd - vStart).Rotation();
            }
            return Spawn(ProjClass, Owner, default, vStart, R) as HP.Sim.Engine.Projectile;
        }
    }
}

namespace HP.Game.HP2.HPParticle
{
    using HP.Game.HP2.hgame;

    /// <summary>Hand port of HPParticle.BasilEyeGlow (the Basilisk's eye glow: grows over Glow's time span).</summary>
    public partial class BasilEyeGlow
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => Glow(1.0f);

        public virtual void Glow(float Time)
        {
            if (Time > 0f)
            {
                GlowTimeSpan = Time;
                GlowTime = 0f;
                GotoState("stateGlow");
            }
            else
            {
                EnableEmission(false);
                GotoState("stateIdle");
            }
        }

        public partial class stateGlow
        {
            public override void BeginState(Actor a) => ((BasilEyeGlow)a).EnableEmission(true);

            public override void Tick(Actor a, float dtime)
            {
                var self = (BasilEyeGlow)a;
                self.GlowTime += dtime;
                if (self.GlowTime >= self.GlowTimeSpan) self.GlowTime = self.GlowTimeSpan;
                float Scale = 1.0f + self.GlowTime / self.GlowTimeSpan * 50f;
                var d = BasilDefaults.Of<BasilEyeGlow>();
                self.ParticlesPerSec.Base = d.ParticlesPerSec.Base * Scale / 10f;
                self.SourceHeight.Base = d.SourceHeight.Base * Scale / 4f;
                self.SourceWidth.Base = d.SourceWidth.Base * Scale / 4f;
                self.SourceDepth.Base = d.SourceDepth.Base * Scale / 4f;
                self.SizeWidth.Base = d.SizeWidth.Base * Scale;
                self.SizeLength.Base = d.SizeLength.Base * Scale;
            }
        }
    }
}
