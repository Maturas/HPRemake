using System;
using System.Collections.Generic;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

// hp3content8: the boggart fights of HP3_Adv2ExpPatronum (GState070) — HGame.DementorManager (waves, the battle centre,
// the hero held in StateNoPawnMoveCanTurn) and HGame.DementorBoss (work/hp3/src/HGame/DementorBoss.uc: circles the
// centre, closing in; a Patronus below full charge knocks it back toward the outer ring, a full one freezes it; when every
// dementor of the tag is frozen at once they die and the manager's wave ends), DementorController, DementorSpell.
//
// FB1210 D1/D2 (hp3dementors): the dementor's sounds are played as the script does (PlaySound events, the same random
// draws as before), and its two overlay channels are modelled and drawn (see DementorBoss below): channel 12 (AlertLeft
// at PostBeginPlay, the arms-up blend while the hero's cursor is locked on it, ExitWardrobe out of a cabinet) and
// ActionAnimationChannel 13 (BlownBack while knocked back, Hit → AnimEnd(13) → HitSwat on the main channel, HitRecover),
// each a whole-body UE2 blend stage (no AnimBlendParams bone: bone 0) with its own frame, rate and blend alpha;
// FinishAnim(12/13) waits for the channel's own end; stateFrozen's SetAnimRate eases the main channel's rate whatever it
// plays.
//
// Not the original (labelled):
//  * Effects: emitters are spawned as the script does (the presentation draws them); SpawnBoneEffects is not called
//    (EmitterTypeToAttachToBones is None on every placed and spawned dementor).
//  * The overlay channels ignore PlayAnim's tween time (every call here passes 0) and fire no notifies (their sequences
//    have none).
//  * SkinColorModifier (stateKnockBack's tint) and SetSkinColor: presentation, not modelled.
//  * KWHeroController.SimpleShakeView → the hero controller's camera (BaseCam.SimpleShakeView), as the cut scenes' Shake.
namespace HP.Game.HP3.HGame
{
    public partial class Creatures
    {
        /// <summary>Creatures.GetNumActivatedCreatures: other creatures of this class and tag already activated.</summary>
        public virtual int GetNumActivatedCreatures()
        {
            int i = 0;
            foreach (var A in AllActors<Actor>(Tag))
                if (A.GetType() == GetType() || GetType().IsInstanceOfType(A))
                    if (A is Creatures c && A != this && c.bCreatureActivated) i++;
            return i;
        }
    }

    public partial class DementorController
    {
        public override void Global_PreBeginPlay() { base.Global_PreBeginPlay(); Dementor = Pawn as DementorBoss; }
        public override void Global_Possess(Pawn aPawn) { base.Global_Possess(aPawn); Dementor = aPawn as DementorBoss; }
    }

    public partial class DementorSpell
    {
        /// <summary>DementorSpell.Launch: Super; it slows to a stop over DistanceToTravel (AccelFactor = Speed / distance).</summary>
        public override void Launch()
        {
            base.Launch();
            AccelFactor = DistanceToTravel != 0f ? Speed / DistanceToTravel : 0f;
        }

        /// <summary>DementorSpell.Tick: Super; Velocity −= Velocity × AccelFactor × dt.</summary>
        public override void Global_Tick(float dtime)
        {
            base.Global_Tick(dtime);
            Velocity -= Velocity * AccelFactor * dtime;
        }

        /// <summary>DementorSpell.OnSpellHitHPawn: a hero takes Damage; flies on (false).</summary>
        public override bool OnSpellHitHPawn(HPPawn aHit, Vector vHitLocation)
        {
            if (aHit is HPHeroPawn) aHit.TakeDamage(UScript.Int(Damage), Instigator, Location, Velocity * Mass, Name.None);
            return false;
        }

        public override bool OnSpellHitWall(Actor aWall, Vector HitNormal) => false;
    }

    public partial class DementorManager
    {
        /// <summary>DementorManager.IsActive: bStarted.</summary>
        public override bool IsActive() => bStarted;

        static KWHeroController Hero(World w) => Hp3Game.GetHeroController(w);

        /// <summary>
        /// DementorManager.Trigger: the first trigger starts the battle (the hero's fight stance): wave 0 is the placed
        /// dementors tagged TagOfDementors (else a spawned wave), the battle centre (BattleCenterActorTag, else the
        /// manager) and the outer ring's radius (BattleOuterRingTag, else the last dementor's distance, else 400); the
        /// hero circles the centre (bPlayerMoveInCircle: PlayerMoveInCircle) or stands and turns (StateNoPawnMoveCanTurn).
        /// Later triggers: the next wave, or after the last the hero walks again, EventToSendWhenWavesCompleted, the
        /// normal stance, StateInactive.
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (!bStarted)
            {
                bStarted = true;
                (Level.PlayerHeroActor as KWPawn)?.OnEvent("SwitchToFightStanceAnims");
            }
            else CurrentWave++;
            if (CurrentWave == 0)
            {
                DementorBoss dbossSave = null;
                foreach (var dboss in AllActors<DementorBoss>(TagOfDementors).ToList())
                {
                    dboss.dm = this;
                    dboss.Trigger(Other, EventInstigator);
                    if (WaveData.Count >= 1) InitDFromWaveData(dboss);
                    NumDementorsThisWave++;
                    dbossSave = dboss;
                }
                if (NumDementorsThisWave == 0) dbossSave = SpawnWaveOfDementors();
                if (!BattleCenterActorTag.IsNone) BattleCenterActor = AllActors<Actor>(BattleCenterActorTag).FirstOrDefault();
                if (BattleCenterActor == null) BattleCenterActor = this;
                if (!BattleOuterRingTag.IsNone)
                {
                    var A = AllActors<Actor>(BattleOuterRingTag).FirstOrDefault();
                    if (A != null) BattleOuterRingRadius = VSize2D(A.Location - BattleCenterActor.Location);
                }
                if (BattleOuterRingRadius == 0f)
                    BattleOuterRingRadius = dbossSave != null ? VSize2D(dbossSave.Location - BattleCenterActor.Location) : 400f;
                var hc = Hero(XLevel);
                if (hc != null)
                {
                    hc.ActorToMoveAround = BattleCenterActor;
                    hc.ActorToMoveAroundRadius = PlayerMoveRadiusFromCenter;
                    hc.GotoState(bPlayerMoveInCircle ? "PlayerMoveInCircle" : "StateNoPawnMoveCanTurn");
                }
            }
            else if (CurrentWave >= WaveData.Count)
            {
                Hero(XLevel)?.GotoState("PlayerWalking");
                TriggerEvent(EventToSendWhenWavesCompleted, this, null);
                (Level.PlayerHeroActor as KWPawn)?.OnEvent("SwitchToNormalStanceAnims");
                GotoState("StateInactive");
            }
            else SpawnWaveOfDementors();
        }

        /// <summary>DementorManager.SpawnWaveOfDementors: the wave's spawn points (its tag, else DementorSpawnPointsTag),
        /// shuffled (3 × count random neighbour swaps), NumDementors dementors spawned there facing the centre, given the
        /// wave's data and triggered.</summary>
        public virtual DementorBoss SpawnWaveOfDementors()
        {
            var DSPTag = !WaveData[CurrentWave].DementorSpawnPointsTag.IsNone ? WaveData[CurrentWave].DementorSpawnPointsTag : DementorSpawnPointsTag;
            var points = AllActors<Actor>(DSPTag).ToList();
            NumDementorsThisWave = WaveData[CurrentWave].NumDementors;
            if (points.Count < NumDementorsThisWave) NumDementorsThisWave = points.Count;
            if (NumDementorsThisWave <= 0) NumDementorsThisWave = 1;
            if (points.Count > 1)
                for (int i = 0; i < points.Count * 3; i++)
                {
                    int i1 = Rand(points.Count - 1);
                    (points[i1], points[i1 + 1]) = (points[i1 + 1], points[i1]);
                }
            DementorBoss dboss = null;
            for (int i = 0; i < NumDementorsThisWave; i++)
            {
                if (i >= points.Count) break;   // the original reads None (no spawn point): Accessed None
                // hp3content12: on the first wave of a manager with no placed dementors (HP3_DementorBattle's second
                // battle) BattleCenterActor is not set yet — the original reads None.Location, i.e. (0,0,0) (Accessed None).
                var to = ((BattleCenterActor != null ? BattleCenterActor.Location : default) - points[i].Location) * new Vector(1f, 1f, 0f);
                dboss = FancySpawn(typeof(DementorBoss), null, TagOfDementors, points[i].Location, to.Rotation()) as DementorBoss;
                if (dboss == null) continue;
                dboss.dm = this;
                InitDFromWaveData(dboss);
                dboss.Trigger(this, null);
            }
            return dboss;
        }

        /// <summary>DementorManager.InitDFromWaveData: the wave's non-zero values replace the dementor's.</summary>
        public virtual void InitDFromWaveData(DementorBoss dboss)
        {
            var w = WaveData[CurrentWave];
            if (w.DementorKnockBackDistance > 0f) dboss.DementorKnockBackDistance = w.DementorKnockBackDistance;
            if (w.DementorKnockBackSpeed > 0f) dboss.DementorKnockBackSpeed = w.DementorKnockBackSpeed;
            if (w.AngularMovementSpeedMin > 0) dboss.AngularMovementSpeedMin = w.AngularMovementSpeedMin;
            if (w.AngularMovementSpeedMax > 0) dboss.AngularMovementSpeedMax = w.AngularMovementSpeedMax;
            if (w.AngularMovementAccel > 0) dboss.AngularMovementAccel = w.AngularMovementAccel;
            if (w.TimeBetweenSpeedChanges > 0f) dboss.TimeBetweenSpeedChanges = w.TimeBetweenSpeedChanges;
            if (w.DirectionChangePercentChance > 0f) dboss.DirectionChangePercentChance = w.DirectionChangePercentChance;
            if (w.RadialMovementSpeed > 0f) dboss.RadialMovementSpeed = w.RadialMovementSpeed;
            if (w.FreezeTimeLong > 0f) dboss.FreezeTimeLong = w.FreezeTimeLong;
            if (w.TouchDamage > 0) dboss.TouchDamage = w.TouchDamage;
        }

        public virtual bool FinaleWaveOfDementors() => bLastWaveIsFinaleWave && CurrentWave >= WaveData.Count - 1;

        /// <summary>
        /// DementorManager.OnEvent: DementorsKilled — the defeat effect at the hero (the last wave's, with the wand's finale
        /// emitter), the wave's and the manager's wave events, the view shake; after the last wave (a finale wave's
        /// dementors renamed LastDem0..) the manager ends the battle (Trigger), else the next wave (after
        /// TimeDelayBeforeNextWave, unless a trigger starts it). BeatBoss: every active dementor freezes.
        /// </summary>
        public virtual void Global_OnEvent(Name E)
        {
            if (E == "DementorsKilled")
            {
                var hero = Level.PlayerHeroActor;
                if (CurrentWave >= WaveData.Count - 1)
                {
                    Spawn(DementorsLastWaveDefeatedEffect, null, default, hero != null ? hero.Location : Location);
                    if (DementorsEmitterToAttachWandAtFinale != null)
                    {
                        aEmitterToAttachWandAtFinale = Spawn(DementorsEmitterToAttachWandAtFinale) as HP.Game.HP3.Engine.Emitter;
                        if (aEmitterToAttachWandAtFinale != null) (hero as HPCharacter)?.Wand?.AttachToBone(aEmitterToAttachWandAtFinale, "tip");
                    }
                }
                else Spawn(DementorsDefeatedEffect, null, default, hero != null ? hero.Location : Location);
                int wave = Math.Clamp(CurrentWave, 0, Math.Max(WaveData.Count - 1, 0));
                if (WaveData.Count > 0) TriggerEvent(WaveData[wave].EventToSendWhenWaveCompleted, this, null);
                TriggerEvent(EventToSendWhenWaveCompleted, this, null);
                float shaketime = WaveData.Count > 0 ? WaveData[wave].BeatDementorsShakeTime : 0f;
                if (shaketime == 0f) shaketime = BeatDementorsShakeTime;
                float ShakeMag = WaveData.Count > 0 ? WaveData[wave].BeatDementorsShakeMag : 0f;
                if (ShakeMag == 0f) ShakeMag = BeatDementorsShakeMag;
                Hero(XLevel)?.Camera?.SimpleShakeView(shaketime, ShakeMag);
                if (CurrentWave >= WaveData.Count - 1)
                {
                    if (bLastWaveIsFinaleWave)
                    {
                        int i = 0;
                        foreach (var db in AllActors<DementorBoss>(TagOfDementors).ToList()) db.Tag = new Name("LastDem" + i++);
                    }
                    Trigger(null, null);
                }
                else if (!bTriggerStartsNextWave)
                {
                    if (TimeDelayBeforeNextWave > 0f) SetTimer(TimeDelayBeforeNextWave, false);
                    else Trigger(null, null);
                }
            }
            else if (E == "BeatBoss")
            {
                foreach (var db in AllActors<DementorBoss>().ToList())
                    if (db.IsActive()) db.HandleFreezeSpell();
            }
        }

        public override void Global_Timer() => Trigger(null, null);

        public partial class StateInactive
        {
            public override void BeginState(Actor self) => ((DementorManager)self).bStarted = false;
            public override void Trigger(Actor self, Actor Other, Pawn ei) { }
            public override void OnEvent(DementorManager self, Name E) { }
        }
    }

    public partial class DementorBoss
    {
        // ---- FB1210 D2: the UE2 overlay channels 12 and ActionAnimationChannel (13) (see the file note) ----
        // USkeletalMeshInstance channel state as plain fields (snapshot): sequence, frame 0..1, rate (per second of the
        // 0..1 frame), last frame, looping, ended; blend alpha, its target and the seconds left of AnimBlendToAlpha.

        public const int ArmsChannel = 12;
        public Name Ch12Seq, Ch13Seq;
        public float Ch12Frame, Ch12Rate, Ch12Last, Ch12Alpha, Ch12Target, Ch12BlendLeft;
        public float Ch13Frame, Ch13Rate, Ch13Last, Ch13Alpha, Ch13Target, Ch13BlendLeft;
        public bool Ch12Loop, Ch12Ended, Ch13Loop, Ch13Ended;

        /// <summary>PlayAnim / LoopAnim(Sequence, Rate, 0, Channel) on an overlay channel: from frame 0 at Rate × the
        /// sequence's rate / NumFrames, ending at 1 − 1/NumFrames (as the main channel's PlayAnim).</summary>
        public void ChannelPlayAnim(int channel, Name seq, float rate, bool loop)
        {
            if (XLevel?.Anims == null || !XLevel.Anims.TryGetSequence(Mesh, seq, out var s) || s.NumFrames <= 0) return;
            float r = rate * s.Rate / s.NumFrames, last = 1f - 1f / s.NumFrames;
            if (channel == ArmsChannel) { Ch12Seq = seq; Ch12Frame = 0f; Ch12Rate = r; Ch12Last = last; Ch12Loop = loop; Ch12Ended = false; }
            else if (channel == ActionAnimationChannel) { Ch13Seq = seq; Ch13Frame = 0f; Ch13Rate = r; Ch13Last = last; Ch13Loop = loop; Ch13Ended = false; }
        }

        /// <summary>AnimBlendToAlpha(Channel, Alpha, Time): the channel's alpha moves linearly to Alpha over Time seconds
        /// (at once for Time ≤ 0; AnimBlendParams(Channel, Alpha) is the same with Time 0).</summary>
        public void ChannelBlendToAlpha(int channel, float alpha, float time)
        {
            alpha = Math.Clamp(alpha, 0f, 1f);
            if (channel == ArmsChannel) { Ch12Target = alpha; if (time <= 0f) { Ch12Alpha = alpha; Ch12BlendLeft = 0f; } else Ch12BlendLeft = time; }
            else if (channel == ActionAnimationChannel) { Ch13Target = alpha; if (time <= 0f) { Ch13Alpha = alpha; Ch13BlendLeft = 0f; } else Ch13BlendLeft = time; }
        }

        /// <summary>FinishAnim(Channel)'s condition: the channel's (non-looping) animation has ended, or it plays nothing.</summary>
        public bool ChannelFinished(int channel) => channel == ArmsChannel ? Ch12Seq.IsNone || Ch12Ended || Ch12Rate <= 0f
            : channel == ActionAnimationChannel ? Ch13Seq.IsNone || Ch13Ended || Ch13Rate <= 0f : true;

        /// <summary>GetAnimSequence(Channel) for the overlay channels.</summary>
        public Name ChannelSequence(int channel) => channel == ArmsChannel ? Ch12Seq : channel == ActionAnimationChannel ? Ch13Seq : AnimSequence;

        static void AdvanceBlend(ref float alpha, float target, ref float left, float dt)
        {
            if (left <= 0f) return;
            alpha += (target - alpha) * Math.Min(dt / left, 1f);
            left -= dt;
            if (left <= 0f) { alpha = target; left = 0f; }
        }

        /// <summary>One channel's frame for a tick; true when it reached its end this tick (AnimEnd(Channel)).</summary>
        static bool AdvanceFrame(ref float frame, float rate, float last, bool loop, ref bool ended, float dt)
        {
            if (ended || rate <= 0f) return false;
            float now = frame + rate * dt;
            if (!loop)
            {
                if (now < last) { frame = now; return false; }
                frame = last;
                ended = true;
                return true;
            }
            if (now < 1f) { frame = now; return false; }
            frame = now - (float)Math.Floor(now);
            return true;
        }

        /// <summary>USkeletalMeshInstance::UpdateAnimation for channels 12 and 13 (after the main channel): the blend
        /// alphas, the frames, AnimEnd(Channel) at an end (the dementor's only listener: stateFrozen's, on 13).</summary>
        public override void Ue2TickExtraChannels(float dt)
        {
            base.Ue2TickExtraChannels(dt);
            AdvanceBlend(ref Ch12Alpha, Ch12Target, ref Ch12BlendLeft, dt);
            AdvanceBlend(ref Ch13Alpha, Ch13Target, ref Ch13BlendLeft, dt);
            if (!Ch12Seq.IsNone) AdvanceFrame(ref Ch12Frame, Ch12Rate, Ch12Last, Ch12Loop, ref Ch12Ended, dt);
            if (!Ch13Seq.IsNone && AdvanceFrame(ref Ch13Frame, Ch13Rate, Ch13Last, Ch13Loop, ref Ch13Ended, dt))
                ChannelAnimEnd(ActionAnimationChannel);
        }

        /// <summary>AnimEnd(Channel) for an overlay channel: HPPawn.AnimEnd passes it up (nothing); stateFrozen's below.</summary>
        public virtual void ChannelAnimEnd(int channel)
        {
            if (channel == ActionAnimationChannel && IsInState("stateFrozen") && Ch13Seq == "Hit") stateFrozen.HitEnded(this);
        }

        /// <summary>The overlay channels drawn now (alpha above 0), as whole-body blend stages (bone 0) in channel order.</summary>
        public void OverlayStages(List<Ue2BlendStage> into)
        {
            if (!Ch12Seq.IsNone && Ch12Alpha > 0f) into.Add(new Ue2BlendStage { Bone = Name.None, Sequence = Ch12Seq, Frame = Ch12Frame, Alpha = Ch12Alpha, Stage = ArmsChannel });
            if (!Ch13Seq.IsNone && Ch13Alpha > 0f) into.Add(new Ue2BlendStage { Bone = Name.None, Sequence = Ch13Seq, Frame = Ch13Frame, Alpha = Ch13Alpha, Stage = ActionAnimationChannel });
        }

        public override void Ue2DrawnBlendStages(List<Ue2BlendStage> into)
        {
            base.Ue2DrawnBlendStages(into);
            OverlayStages(into);
        }

        /// <summary>Actor.SetAnimRate(rate) for the main channel: AnimRate = rate × the sequence's rate / NumFrames (as
        /// PlayAnim's; the native is not in HP.Sim).</summary>
        void SetMainAnimRate(float rate)
        {
            if (XLevel?.Anims != null && XLevel.Anims.TryGetSequence(Mesh, AnimSequence, out var s) && s.NumFrames > 0) AnimRate = rate * s.Rate / s.NumFrames;
        }

        static ObjRef Snd(string name) => new ObjRef("SoundEffects." + name);
        void PlaySnd(string name, float vol, float pitch, float? radius = null) => PlaySound(Snd(name), SoundSlot.None, vol, false, radius, pitch);

        static int RotationDir(int A, int B)
        {
            A = (B - A) & 65535;
            if ((A & 32768) != 0) A |= -32768;
            return A;
        }

        static Vector V2(Vector v) => new Vector(v.X, v.Y, 0f);
        static Vector Normal2D(Vector v) => V2(v).SafeNormal();

        /// <summary>
        /// DementorBoss.PostBeginPlay: Super (Dementor → Creatures.PostBeginPlay: myRandSeed, RandomlyChangeAtts, HPPawn's,
        /// CreateKWAIController), the saved accel/run speed/yaw rate and the initial-move overrides (all 0 here), the
        /// AlertLeft overlay on channel 12 (at alpha 0: the arms-up pose the cursor lock blends in). Creatures.PostBeginPlay is ported here for the
        /// boss only (as Bundimun's), so the other creatures' runs and the HP3 goldens are unchanged.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            myRandSeed = FRand();
            RandomlyChangeAtts(myRandSeed);
            HPPawnPostBeginPlay();
            CreateKWAIController();
            if (EmitterTypeToAttachToBones != null) SpawnBoneEffects();
            AccelRateSave = AccelRate;
            GroundRunSpeedSave = GroundRunSpeed;
            RotationRateYawSave = RotationRate.Yaw;
            if (InitialMoveAccelRate != 0f) AccelRate = InitialMoveAccelRate;
            if (InitialMoveGroundRunSpeed != 0f) { GroundSpeed = InitialMoveGroundRunSpeed; GroundRunSpeed = InitialMoveGroundRunSpeed; }
            if (InitialMoveRotationRateYaw != 0f) RotationRate.Yaw = UScript.Int(InitialMoveRotationRateYaw);
            ChannelBlendToAlpha(ArmsChannel, 0f, 0f);             // AnimBlendParams(12, 0.0)
            ChannelPlayAnim(ArmsChannel, "AlertLeft", 1f, false);  // PlayAnim('AlertLeft', 1.0, 0.0, 12)
        }

        /// <summary>Creatures.RandomlyChangeAtts (inherited unchanged; as Bundimun's copy): every RandRange drawn as the
        /// script (the dementor's ranges are the defaults).</summary>
        public override void RandomlyChangeAtts(float randSeed)
        {
            float SizeModifier = RandRange(RandSizeRange.Min, RandSizeRange.Max);
            DrawScale *= SizeModifier;
            SetCollisionSize(CollisionRadius * SizeModifier, CollisionHeight * SizeModifier);
            float sx = RandRange(RandSizeRange_X.Min, RandSizeRange_X.Max);
            float sy = RandRange(RandSizeRange_Y.Min, RandSizeRange_Y.Max);
            float sz = RandRange(RandSizeRange_Z.Min, RandSizeRange_Z.Max);
            DrawScale3D = new Vector(DrawScale3D.X * sx, DrawScale3D.Y * sy, DrawScale3D.Z * sz);
            float speedModifier = RandRange(RandSpeedRange.Min, RandSpeedRange.Max);
            GroundRunSpeed *= speedModifier;
            GroundWalkSpeed *= speedModifier;
            BaseMovementRate *= speedModifier;
            // fDefaultAnimRate, fDefaultTweenTime *= speedModifier: Actor.PlayFX defaults, no C# field (unused here)
            fAttackRange *= RandRange(0.8f, 1.2f);
            TimeBetweenAttacks *= RandRange(0.8f, 1.2f);
            if (RandColorRange.Min != 1f || RandColorRange.Max != 1f)
            {
                RandRange(RandColorRange.Min, RandColorRange.Max);
                RandRange(RandColorRange.Min, RandColorRange.Max);
                RandRange(RandColorRange.Min, RandColorRange.Max);
            }
        }

        /// <summary>Creatures.Tick: Super (KWPawn's), the time since the last attack, MakeDecision (empty for the boss).</summary>
        public override void Global_Tick(float dtime)
        {
            KWPawnTick(dtime);
            fTimeSinceLastAttack += dtime;
        }

        public virtual bool Global_IsActive() => true;

        public virtual void SpawnBoneEffects(bool bDeathEffects = false) { }   // see the file note
        public virtual void SpawnBoneEffect(Name N, bool bDeathEffects) { }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("StateActive");

        /// <summary>DementorBoss.Bump: Super; a hero takes TouchDamage, pushed away.</summary>
        public override void Global_Bump(Actor Other)
        {
            base.Global_Bump(Other);
            if (Other is HPHeroPawn hero) hero.TakeDamage(TouchDamage, this, Location, Normal(Other.Location - Location) * 100f, Name.None);
        }

        /// <summary>DementorBoss.OnEvent: Super; CursorUnlockedOnMe lowers the arms (channel 12 blended out over 1.3-1.8 s);
        /// DestroyMistEffect kills the ground halo.</summary>
        public override void Global_OnEvent(Name E)
        {
            base.Global_OnEvent(E);
            if (bHoldingArmsUp && E == "CursorUnlockedOnMe")
            {
                ChannelBlendToAlpha(ArmsChannel, 0f, RandRange(1.3f, 1.8f));
                bHoldingArmsUp = false;
            }
            else if (E == "DestroyMistEffect" && aEmitterToAttachToDementor != null)
            {
                aEmitterToAttachToDementor.Kill();
                aEmitterToAttachToDementor = null;
            }
        }

        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            aEmitterToAttachToDementor?.Kill();
        }

        /// <summary>DementorBoss.PlayShortSnarlSound: one of two breaths or a screech (SLOT_None, pitch 0.8-1).</summary>
        public virtual void PlayShortSnarlSound()
        {
            switch (Rand(3))
            {
                case 0: PlaySnd("Creatures.dementor_breath02", 1f, RandRange(0.8f, 1f)); break;
                case 1: PlaySnd("Creatures.dementor_breath03", 1f, RandRange(0.8f, 1f)); break;
                case 2: PlaySnd("Creatures.dementor_screech05", 0.5f, RandRange(0.8f, 1f)); break;
            }
        }

        /// <summary>DementorBoss.PlayMoveTowardsSound: a breath, a scream or a suck (SLOT_None, pitch 0.8-1).</summary>
        public virtual void PlayMoveTowardsSound()
        {
            switch (Rand(6))
            {
                case 0: PlaySnd("Creatures.dementor_breath", 1f, RandRange(0.8f, 1f)); break;
                case 1: PlaySnd("Creatures.dementor_breath_alt", 1f, RandRange(0.8f, 1f)); break;
                case 2: PlaySnd("Creatures.dementor_scream", 1f, RandRange(0.8f, 1f)); break;
                case 3: PlaySnd("Creatures.dementor_suck01", 0.4f, RandRange(0.8f, 1f)); break;
                case 4: PlaySnd("Creatures.dementor_suck02", 0.4f, RandRange(0.8f, 1f)); break;
                case 5: PlaySnd("Creatures.dementor_suck03", 0.4f, RandRange(0.8f, 1f)); break;
            }
        }

        /// <summary>DementorBoss.OnHandleSpell: a Patronus — its charge level, the knock-back direction (away from the
        /// caster) and percent; below the full charge a knock-back, at it a freeze.</summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            if (!(spell is PatronumSpell pSpell)) return false;
            SpellPowerIndex = pSpell.currentCIndex;
            var from = castedBy != null ? castedBy.Location : spell.Location;
            DementorKnockBackDir = Normal2D(Location - from);
            LastKnockBackPercent = pSpell.GetChargePercent();
            if (pSpell.currentCIndex < 2)
            {
                int vol = 10;                           // local int vol (the script's type)
                if (pSpell.currentCIndex == 0) vol = 0; // vol = 0.3: truncated to 0 by the int, as the original
                HandleKockBackSpell(vol);
            }
            else HandleFreezeSpell();
            return true;
        }

        /// <summary>DementorBoss.HandleKockBackSpell: a breath sound at <paramref name="vol"/>; inside the outer ring: stateKnockBack.</summary>
        public virtual void Global_HandleKockBackSpell(float vol)
        {
            switch (Rand(3))
            {
                case 0: PlaySnd("Creatures.dementor_breath02", vol, RandRange(0.8f, 1.2f)); break;
                case 1: PlaySnd("Creatures.dementor_breath03", vol, RandRange(0.8f, 1.2f)); break;
                case 2: PlaySnd("Creatures.dementor_breath04", vol, RandRange(0.8f, 1.2f)); break;
            }
            if (dm != null && VSize2D(Location - dm.BattleCenterActor.Location) < dm.BattleOuterRingRadius) GotoState("stateKnockBack");
        }

        public virtual void Global_HandleFreezeSpell()
        {
            SpellPowerIndex = 2;
            FreezeTime = FreezeTimeLong;
            GotoState("stateFrozen");
        }

        /// <summary>DementorBoss.ShootSpell: a DementorSpell from the head toward the hero (±100 sideways, 10-30 up), slowing
        /// to a stop 1.15 × the distance away.</summary>
        public virtual void ShootSpell()
        {
            var VStart = Ue2GetBoneCoords("Body_Head", out var c) ? c.Origin : Location;
            var hero = Level.PlayerHeroActor;
            if (hero == null) return;
            var V = hero.Location + new Vector(RandRange(-100f, 100f), RandRange(-100f, 100f), RandRange(10f, 30f));
            var A = Spawn(typeof(DementorSpell), null, default, VStart, (V - VStart).Rotation()) as DementorSpell;
            if (A == null) return;
            A.DistanceToTravel = VSize(V - VStart) * 1.15f;
            A.Launch();
        }

        // ---- stateKnockBack's functions, shared with stateFrozen (which extends it; see the scaffold note) ----

        static void KnockBackBeginState(DementorBoss self)
        {
            self.DementorKnockBackStartTime = self.Level.TimeSeconds;
            self.DementorKnockBackSpeedUse = 0f;
        }

        static void KnockBackStartUp(DementorBoss self, float KnockBackDistance, float KnockBackSpeed)
        {
            var dm = self.dm;
            if (VSize2D(self.Location - dm.BattleCenterActor.Location) >= dm.BattleOuterRingRadius || KnockBackDistance < 0.1f) KnockBackDistance = 0.1f;
            self.DementorKnockBackSpeedUse = KnockBackSpeed;
            float D = KnockBackDistance * self.LastKnockBackPercent;
            if (D < 0.01f) D = 0.01f;
            self.DementorKnockBackAccel = -0.5f * self.DementorKnockBackSpeedUse * self.DementorKnockBackSpeedUse / D;
            self.Velocity = self.DementorKnockBackDir * self.DementorKnockBackSpeedUse;
            self.AccelRate = -self.DementorKnockBackAccel;
            self.DestGroundSpeed = self.DementorKnockBackSpeedUse;
            self.GroundSpeed = self.DementorKnockBackSpeedUse;
            self.Acceleration = Vector.Zero;
            self.DementorKnockBackStartTime = self.Level.TimeSeconds;
        }

        static void KnockBackEndState(DementorBoss self)
        {
            self.AccelRate = self.AccelRateSave;
            self.ChannelBlendToAlpha(self.ActionAnimationChannel, 0f, self.RandRange(0.7f, 1f));
        }

        static void KnockBackTick(DementorBoss self, float dt)
        {
            self.Global_Tick(dt);
            if (self.DementorKnockBackSpeedUse == 0f) return;
            float S = self.DementorKnockBackSpeedUse + self.DementorKnockBackAccel * (self.Level.TimeSeconds - self.DementorKnockBackStartTime);
            if (S > 0f && VSize2D(self.Location - self.dm.BattleCenterActor.Location) < self.dm.BattleOuterRingRadius)
                self.Velocity = self.DementorKnockBackDir * S;
            else
            {
                self.Velocity = Vector.Zero;
                self.DoneWithKnockBackMovement();
            }
            if (float.IsNaN(self.Velocity.X) || float.IsNaN(self.Velocity.Y) || float.IsNaN(self.Velocity.Z)) self.Velocity = Vector.Zero;
        }

        public partial class StateIdle
        {
            public override bool IsActive(DementorBoss self) => false;
        }

        public partial class stateIdle_Finale
        {
            public override bool IsActive(DementorBoss self) => false;   // extends StateIdle
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) { }
        }

        public partial class StateActive
        {
            /// <summary>StateActive.BeginState: stop; the controller looks at the hero; the ground halo.</summary>
            public override void BeginState(Actor a)
            {
                var self = (DementorBoss)a;
                self.Acceleration = Vector.Zero;
                if (self.Controller != null) self.Controller.Focus = self.Level.PlayerHeroActor;
                if (self.EmitterToAttachToDementor != null)
                {
                    self.aEmitterToAttachToDementor = self.Spawn(self.EmitterToAttachToDementor, self) as HP.Game.HP3.Engine.Emitter;
                    self.aEmitterToAttachToDementor?.SetPhysics(EPhysics.PHYS_Trailer);
                }
            }

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>Begin: activated; out of the cabinet (ExitWardrobe on channel 12) when the manager says so; a pause
            /// of 0.45-0.55 s per dementor already active; stateGroan.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DementorBoss)a;
                bool cabinet = self.dm != null && self.dm.bDementorsComeOutOfCabinet;
                switch (pc)
                {
                    case 0:
                        self.bCreatureActivated = true;
                        if (cabinet)
                        {
                            self.ChannelBlendToAlpha(ArmsChannel, 1f, self.RandRange(0.7f, 1f));
                            self.ChannelPlayAnim(ArmsChannel, "ExitWardrobe", self.RandRange(0.75f, 0.85f), false);
                        }
                        self.Sleep(self.RandRange(0.45f, 0.55f) * self.GetNumActivatedCreatures());
                        return 1;
                    case 1:
                        if (cabinet)
                        {
                            if (!self.ChannelFinished(ArmsChannel)) { self.Sleep(0.05f); return 1; }   // FinishAnim(12)
                            self.ChannelBlendToAlpha(ArmsChannel, 0f, self.RandRange(0.7f, 1f));
                        }
                        self.GotoState("stateGroan");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateGroan
        {
            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>Begin: stop; 0.1-0.7 s; the first time a groan and 1-1.5 s; a snarl; 'patrol' looped, the idle becomes
            /// AttackApproachFly; 0.8 s; stateMoveTowards2.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DementorBoss)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Sleep(self.RandRange(0.1f, 0.7f));
                        return 1;
                    case 1:
                        if (!self.bDidFirstGroanAnim)
                        {
                            self.bDidFirstGroanAnim = true;
                            switch (self.Rand(3))
                            {
                                case 0: self.PlaySnd("Creatures.dementor_suck01", 0.8f, self.RandRange(0.9f, 1.1f)); break;
                                case 1: self.PlaySnd("Creatures.dementor_suck02", 0.8f, self.RandRange(0.9f, 1.1f)); break;
                                case 2: self.PlaySnd("Creatures.dementor_suck03", 0.8f, self.RandRange(0.9f, 1.1f)); break;
                            }
                            self.Sleep(self.RandRange(1f, 1.5f));
                            return 2;
                        }
                        goto case 2;
                    case 2:
                        self.PlayShortSnarlSound();
                        self.IdleAnimName = "patrol";
                        self.LoopAnim(self.IdleAnimName, 0.6f, 0.75f);
                        self.IdleAnimName = "AttackApproachFly";
                        self.Sleep(0.8f);
                        return 3;
                    case 3:
                        self.GotoState("stateMoveTowards2");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateMoveTowards
        {
            /// <summary>stateMoveTowards.PickNewMoveToDest (the state is not entered by this level's code paths: stateGroan
            /// goes to stateMoveTowards2).</summary>
            public override Vector PickNewMoveToDest(DementorBoss self)
            {
                var hero = self.Level.PlayerHeroActor;
                float D = VSize2D(hero.Location - self.Location);
                if (D > self.InnerMovementRadius)
                {
                    var R = ((hero.Location - self.Location) * new Vector(1f, 1f, 0f)).Rotation();
                    R.Yaw += UScript.Int(self.RandRange(-2000f, 2000f));
                    D = Math.Clamp(self.RandRange(80f, 120f), 0f, D);
                    return self.Location + R.Vector() * D;
                }
                return hero.Location + Normal((self.Location - hero.Location) * new Vector(1f, 1f, 0f)) * (hero.CollisionRadius + self.CollisionRadius);
            }

            public override void Tick(Actor a, float dt)
            {
                var self = (DementorBoss)a;
                self.Global_Tick(dt);
                if (self.InitialMoveDoneRadius != 0f && VSize(self.Level.PlayerHeroActor.Location - self.Location) < self.InitialMoveDoneRadius)
                {
                    self.AccelRate = self.AccelRateSave;
                    self.bTweenGroundSpeed = true;
                    self.DestGroundSpeed = self.GroundRunSpeedSave;
                    self.GroundRunSpeed = self.GroundRunSpeedSave;
                    self.RotationRate.Yaw = UScript.Int(self.RotationRateYawSave);
                    self.InitialMoveDoneRadius = 0f;
                }
            }

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>Not reached on this level (see PickNewMoveToDest): straight to stateMoveTowards2 (labelled; the
            /// original's KWAIController.DoMoveTo walk is not ported).</summary>
            public override int Code(Actor a, int pc)
            {
                ((DementorBoss)a).GotoState("stateMoveTowards2");
                return Stop;
            }
        }

        public partial class stateMoveTowards2
        {
            public override void BeginState(Actor a) => Timer(a);

            public override void EndState(Actor a) => ((DementorBoss)a).OnEvent("CursorUnlockedOnMe");

            /// <summary>stateMoveTowards2.Timer: a new angular speed, away from the other dementors of the tag (the sign of
            /// the summed angular distances, nearer ones weighted more); the next change after TimeBetweenSpeedChanges ×
            /// 0.7-1.6 (a third of it for the first QuickDirChangeCounter changes).</summary>
            public override void Timer(Actor a)
            {
                var self = (DementorBoss)a;
                var center = self.dm.BattleCenterActor.Location;
                int MyYaw = (self.Location - center).Rotation().Yaw;
                float f = 0f;
                foreach (var A in self.AllActors<DementorBoss>(self.Tag))
                {
                    if (A == self) continue;
                    float AngularDist = RotationDir((A.Location - center).Rotation().Yaw, MyYaw);
                    float q = Math.Max(Math.Abs(AngularDist * 0.001f), 0.01f);
                    f += AngularDist / (q * q);
                }
                self.AngularMovementSpeedDest = UScript.Int(self.PickRandomAngularMoveSpeed());
                if (f < 0f) self.AngularMovementSpeedDest *= -1;
                f = self.TimeBetweenSpeedChanges;
                if (self.QuickDirChangeCounter-- > 0) f *= 0.333f;
                self.SetTimer(f * self.RandRange(0.7f, 1.6f), false);
            }

            public override float PickRandomAngularMoveSpeed(DementorBoss self)
            {
                if (Math.Abs(self.AngularMovementSpeedDest) < (self.AngularMovementSpeedMin + self.AngularMovementSpeedMax) / 2)
                    return self.RandRange(self.AngularMovementSpeedMin, self.AngularMovementSpeedMin * 0.75f + self.AngularMovementSpeedMax * 0.25f);
                return self.RandRange(self.AngularMovementSpeedMin * 0.25f + self.AngularMovementSpeedMax * 0.75f, self.AngularMovementSpeedMax);
            }

            /// <summary>
            /// stateMoveTowards2.Tick: arms up/down with the hero's cursor; the angular speed toward its goal (accel); the
            /// acceleration: around the centre (tangent × the speed at this radius) plus RadialMovementSpeed inward, inside
            /// PlayerMoveRadiusFromCenter toward the hero; steering around a dementor it bumped; Flee1/Flee2/idle loops by
            /// the hero's distance; × 1000; the speed capped at max(|tangential speed|, RadialMovementSpeed).
            /// </summary>
            public override void Tick(Actor a, float dt)
            {
                var self = (DementorBoss)a;
                self.Global_Tick(dt);
                if (self.bDeleteMe) return;
                var hero = self.Level.PlayerHeroActor;
                var cursor = (hero?.Controller as HPHeroController)?.Cursor as SpellCursor;
                if (!self.bHoldingArmsUp && cursor != null && cursor.aCurrentTarget == self) self.OnEvent("CursorLockedOnMe");
                else if (self.bHoldingArmsUp && (cursor == null || cursor.aCurrentTarget != self)) self.OnEvent("CursorUnlockedOnMe");
                if (self.AngularMovementSpeed < self.AngularMovementSpeedDest)
                {
                    self.AngularMovementSpeed = UScript.Int(self.AngularMovementSpeed + self.AngularMovementAccel * dt);
                    if (self.AngularMovementSpeed > self.AngularMovementSpeedDest) self.AngularMovementSpeed = self.AngularMovementSpeedDest;
                }
                else if (self.AngularMovementSpeed > self.AngularMovementSpeedDest)
                {
                    self.AngularMovementSpeed = UScript.Int(self.AngularMovementSpeed - self.AngularMovementAccel * dt);
                    if (self.AngularMovementSpeed < self.AngularMovementSpeedDest) self.AngularMovementSpeed = self.AngularMovementSpeedDest;
                }
                var center = self.dm.BattleCenterActor.Location;
                float D = VSize2D(self.Location - center);
                float Speed = D * self.AngularMovementSpeed * 2f * 3.1416f / 65536f;
                var vR = D != 0f ? V2(center - self.Location) / D : Vector.Zero;
                if (D > self.dm.PlayerMoveRadiusFromCenter)
                    self.Acceleration = Vector.Cross(vR, new Vector(0f, 0f, 1f)) * Speed + vR * self.RadialMovementSpeed;
                else
                    self.Acceleration = Vector.Cross(vR, new Vector(0f, 0f, 1f)) * Speed * 0.1f + V2(hero.Location - self.Location) * self.RadialMovementSpeed;
                if (self.AvoidActor != null)
                {
                    vR = V2(self.AvoidActor.Location - self.Location);
                    self.Acceleration += Normal(Vector.Cross(Vector.Cross(vR, self.Acceleration), vR)) * VSize(self.Acceleration) * 5f;
                    if (self.Level.TimeSeconds - self.AvoidActorTimeStart > self.AvoidActorTime) self.AvoidActor = null;
                }
                D = VSize2D(self.Location - hero.Location);
                if (D < self.ArmsUpAnimCloseDistance)
                {
                    if (self.GetAnimSequence() != "Flee1")
                    {
                        self.LoopAnim("Flee1", 1f, self.RandRange(1.7f, 2.3f));
                        self.PlayMoveTowardsSound();
                        self.PlayShortSnarlSound();
                    }
                }
                else if (D < self.ArmsUpAnimFarDistance)
                {
                    if (self.GetAnimSequence() != "Flee2")
                    {
                        self.LoopAnim("Flee2", 1f, self.RandRange(1.7f, 2.3f));
                        self.PlayMoveTowardsSound();
                    }
                }
                else if (self.GetAnimSequence() != self.IdleAnimName)
                    self.LoopAnim(self.IdleAnimName, self.IdleAnimFrameRate, self.RandRange(1.7f, 2.3f));
                self.Acceleration *= 1000f;
                self.DestGroundSpeed = Math.Max(Math.Abs(Speed), self.RadialMovementSpeed);
                float v2 = VSize2D(self.Velocity);
                if (v2 > self.DestGroundSpeed) self.Velocity *= self.DestGroundSpeed / v2;
                if (float.IsNaN(self.Acceleration.X) || float.IsNaN(self.Acceleration.Y) || float.IsNaN(self.Acceleration.Z)) self.Acceleration = Vector.Zero;
                if (float.IsNaN(self.Velocity.X) || float.IsNaN(self.Velocity.Y) || float.IsNaN(self.Velocity.Z)) self.Velocity = Vector.Zero;
            }

            /// <summary>stateMoveTowards2.Bump: Global.Bump (touch damage); a dementor bumped is avoided for AvoidActorTime
            /// (the velocity turned along it).</summary>
            public override void Bump(Actor a, Actor Other)
            {
                var self = (DementorBoss)a;
                self.Global_Bump(Other);
                if (Other is DementorBoss && self.AvoidActor == null)
                {
                    self.AvoidActor = Other;
                    self.AvoidActorTimeStart = self.Level.TimeSeconds;
                    var vR = V2(Other.Location - self.Location);
                    float s = VSize(self.Velocity);
                    self.Velocity = Normal(self.Velocity + Normal(Vector.Cross(Vector.Cross(vR, self.Velocity), vR)) * s) * s;
                    if (float.IsNaN(self.Velocity.X) || float.IsNaN(self.Velocity.Y) || float.IsNaN(self.Velocity.Z)) self.Velocity = Vector.Zero;
                }
            }

            public override void OnEvent(KWPawn a, Name E)
            {
                var self = (DementorBoss)a;
                self.Global_OnEvent(E);
                if (!self.bHoldingArmsUp && E == "CursorLockedOnMe")
                {
                    self.ChannelBlendToAlpha(ArmsChannel, 1f, self.RandRange(1.3f, 1.8f));   // the arms-up overlay
                    self.bHoldingArmsUp = true;
                }
            }

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            public override int Code(Actor a, int pc)
            {
                var self = (DementorBoss)a;
                self.bTweenGroundSpeed = true;
                self.DestGroundSpeed = self.GroundRunSpeed;
                self.PlayMoveTowardsSound();
                self.LoopAnim(self.IdleAnimName, self.IdleAnimFrameRate, self.RandRange(0.5f, 0.7f));
                return Stop;
            }
        }

        public partial class stateKnockBack
        {
            public override void BeginState(Actor a) => KnockBackBeginState((DementorBoss)a);
            public override void StartUp(DementorBoss self, float KnockBackDistance, float KnockBackSpeed) => KnockBackStartUp(self, KnockBackDistance, KnockBackSpeed);
            public override void EndState(Actor a) => KnockBackEndState((DementorBoss)a);
            public override void Tick(Actor a, float dt) => KnockBackTick((DementorBoss)a, dt);
            public override void DoneWithKnockBackMovement(DementorBoss self) => self.GotoState("stateMoveTowards2");

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>Begin: StartUp(the knock-back distance and speed); BlownBack looped on the action channel, blended in.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DementorBoss)a;
                self.StartUp(self.DementorKnockBackDistance, self.DementorKnockBackSpeed);
                self.ChannelPlayAnim(self.ActionAnimationChannel, "BlownBack", self.RandRange(0.9f, 1.1f), true);
                self.ChannelBlendToAlpha(self.ActionAnimationChannel, 1f, self.RandRange(0.7f, 1f));
                return Stop;
            }
        }

        public partial class stateShoot
        {
            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>Begin (not reached on this level: stateMoveTowards, which leads here, is not entered): look at the
            /// hero, Attack; at frame 60 the spell; to the end; the idle; stateMoveTowards2.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DementorBoss)a;
                switch (pc)
                {
                    case 0:
                        if (self.Controller != null) self.Controller.Focus = self.Level.PlayerHeroActor;
                        self.PlayShortSnarlSound();
                        self.PlayAnim("Attack", 1f, 1.25f);
                        return 1;
                    case 1:
                        if (self.Ue2GetAnimFrame() < 60f && self.AnimSequence == "Attack" && !self.bAnimFinished) { self.Sleep(0.001f); return 1; }
                        self.PlayShortSnarlSound();
                        self.ShootSpell();
                        return 2;
                    case 2:
                        if (!(self.bAnimFinished || self.bAnimLoop || (self.AnimRate == 0f && self.TweenRate == 0f))) { self.Sleep(0.05f); return 2; }
                        self.LoopAnim(self.IdleAnimName, self.IdleAnimFrameRate, 1f);
                        self.GotoState("stateMoveTowards2");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateFrozen
        {
            /// <summary>stateFrozen.BeginState: Super (stateKnockBack's); the frozen cloud.</summary>
            public override void BeginState(Actor a)
            {
                var self = (DementorBoss)a;
                KnockBackBeginState(self);
                if (self.EmitterTypeForFrozenEffect != null)
                {
                    self.EmitterFrozenEffect = self.Spawn(self.EmitterTypeForFrozenEffect, self) as HP.Game.HP3.Engine.Emitter;
                    self.EmitterFrozenEffect?.SetPhysics(EPhysics.PHYS_Trailer);
                }
            }

            public override void EndState(Actor a)
            {
                var self = (DementorBoss)a;
                KnockBackEndState(self);
                self.EmitterFrozenEffect?.Kill();
            }

            public override bool OnHandleSpell(HPPawn self, baseSpell spell, Vector vHitLocation, Pawn castedBy) => true;
            public override void HandleKockBackSpell(DementorBoss self, float vol) { }
            public override void HandleFreezeSpell(DementorBoss self) { }
            public override void StartUp(DementorBoss self, float KnockBackDistance, float KnockBackSpeed) => KnockBackStartUp(self, KnockBackDistance, KnockBackSpeed);
            public override void DoneWithKnockBackMovement(DementorBoss self) { }

            /// <summary>stateFrozen.AnimEnd: Super (the action channel's end arrives as <see cref="HitEnded"/> through
            /// DementorBoss.ChannelAnimEnd).</summary>
            public override void AnimEnd(Actor self) => self.Global_AnimEnd();

            /// <summary>stateFrozen.AnimEnd(ActionAnimationChannel) with Hit on it: HitSwat looped on the main channel from
            /// HitAnim_StartRate × 0.9-1.1, the action channel blended out over 0.8-1.2 s.</summary>
            internal static void HitEnded(DementorBoss self)
            {
                self.HitAnim_ChangeTime = Math.Max(self.HitAnim_ChangeTime, 0.01f);
                self.HitAnim_CurrentRate = self.HitAnim_StartRate * self.RandRange(0.9f, 1.1f);
                self.LoopAnim("HitSwat", self.HitAnim_CurrentRate, 0f);
                self.ChannelBlendToAlpha(self.ActionAnimationChannel, 0f, self.RandRange(0.8f, 1.2f));
            }

            public override bool AllDementorsAreFrozen(DementorBoss self)
            {
                foreach (var A in self.AllActors<DementorBoss>(self.Tag))
                    if (!A.IsInState("stateFrozen")) return false;
                return true;
            }

            /// <summary>stateFrozen.TellAllDementorsToDie: every dementor of the tag dies (or idles, in a finale wave); the
            /// manager hears DementorsKilled.</summary>
            public override void TellAllDementorsToDie(DementorBoss self)
            {
                foreach (var A in self.AllActors<DementorBoss>(self.Tag).ToList())
                    A.GotoState(self.dm != null && self.dm.FinaleWaveOfDementors() ? "stateIdle_Finale" : "stateDie");
                self.dm?.OnEvent("DementorsKilled");
            }

            public override void KillAllDementorSpells(DementorBoss self)
            {
                foreach (var A in self.AllActors<DementorSpell>().ToList()) A.SpellLifeTime = self.RandRange(0.1f, 0.7f);
            }

            public override void RefreezeOtherDementors(DementorBoss self)
            {
                foreach (var A in self.AllActors<DementorBoss>(self.Tag))
                    if (A != self && A.IsInState("stateFrozen")) A.TimeIWasFrozen = self.Level.TimeSeconds;
            }

            /// <summary>stateFrozen.Tick: Super (stateKnockBack's); the main channel's rate (SetAnimRate) eased from where
            /// it is toward HitAnim_TargetRate over HitAnim_ChangeTime.</summary>
            public override void Tick(Actor a, float dt)
            {
                var self = (DementorBoss)a;
                KnockBackTick(self, dt);
                if (self.bDeleteMe || !self.IsInState("stateFrozen")) return;
                float step = dt / self.HitAnim_ChangeTime * Math.Abs(self.HitAnim_StartRate - self.HitAnim_TargetRate);
                if (self.HitAnim_CurrentRate > self.HitAnim_TargetRate) self.HitAnim_CurrentRate -= step;
                else if (self.HitAnim_CurrentRate < self.HitAnim_TargetRate) self.HitAnim_CurrentRate += step;
                self.SetMainAnimRate(self.HitAnim_CurrentRate);
            }

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>
            /// Begin: pushed out to the outer ring at 1.5 × the knock-back speed; the others' freeze timers renewed; Hit on
            /// the action channel; below the full charge 2 s; at it — whether every dementor is frozen, 2 s, and if they
            /// still all are they die (and their spells fade); then frozen FreezeTime from the last refreeze; HitRecover
            /// to its end; stateMoveTowards2.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DementorBoss)a;
                switch (pc)
                {
                    case 0:
                        self.LastKnockBackPercent = 1f;
                        self.StartUp(self.dm.BattleOuterRingRadius - VSize2D(self.Location - self.dm.BattleCenterActor.Location), self.DementorKnockBackSpeed * 1.5f);
                        self.Acceleration = Vector.Zero;
                        self.RefreezeOtherDementors();
                        self.ChannelPlayAnim(self.ActionAnimationChannel, "Hit", self.RandRange(0.4f, 0.6f), false);
                        self.ChannelBlendToAlpha(self.ActionAnimationChannel, 1f, self.RandRange(0.4f, 0.5f));
                        if (self.SpellPowerIndex < 2)
                        {
                            switch (self.Rand(3))
                            {
                                case 0: self.PlaySnd("Creatures.dementor_suck01", 0.5f, self.RandRange(0.9f, 1.1f)); break;
                                case 1: self.PlaySnd("Creatures.dementor_suck02", 0.5f, self.RandRange(0.9f, 1.1f)); break;
                                case 2: self.PlaySnd("Creatures.dementor_suck03", 0.5f, self.RandRange(0.9f, 1.1f)); break;
                            }
                            self.Sleep(2f);
                            return 4;
                        }
                        self.bEveryOneCanDie1 = self.AllDementorsAreFrozen();
                        self.PlaySnd("Creatures.dementor_breath04", 10f, 1.5f);
                        self.PlaySnd("Creatures.dementor_scream", 10f, self.RandRange(1.2f, 1.6f));
                        self.Sleep(0.5f);
                        return 1;
                    case 1:
                        self.PlaySnd("Objects.obelisk_engage04", 1000f, self.RandRange(0.5f, 0.6f));
                        self.PlaySnd("Creatures.dementor_screech08", 0.6f, self.RandRange(0.9f, 1.1f));
                        self.Sleep(1.5f);
                        return 2;
                    case 2:
                        if (self.bEveryOneCanDie1 && self.AllDementorsAreFrozen())
                        {
                            self.TellAllDementorsToDie();
                            self.KillAllDementorSpells();
                            if (!self.IsInState("stateFrozen")) return Stop;   // this one went to stateDie
                        }
                        self.TimeIWasFrozen = self.Level.TimeSeconds;
                        return 3;
                    case 3:
                        if (self.Level.TimeSeconds - self.TimeIWasFrozen < self.FreezeTime) { self.Sleep(0.1f); return 3; }
                        return 4;
                    case 4:
                        self.ChannelPlayAnim(self.ActionAnimationChannel, "HitRecover", self.RandRange(0.8f, 1.1f), false);
                        self.ChannelBlendToAlpha(self.ActionAnimationChannel, 1f, self.RandRange(0.6f, 0.8f));
                        return 5;
                    case 5:
                        if (!self.ChannelFinished(self.ActionAnimationChannel)) { self.Sleep(0.05f); return 5; }   // FinishAnim(13)
                        self.GotoState("stateMoveTowards2");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateDie
        {
            public override bool IsActive(DementorBoss self) => false;
            public override bool OnHandleSpell(HPPawn self, baseSpell spell, Vector vHitLocation, Pawn castedBy) => true;
            public override void HandleKockBackSpell(DementorBoss self, float vol) { }
            public override void HandleFreezeSpell(DementorBoss self) { }

            /// <summary>stateDie.DestroyAttachedEffects: the emitters tagged with this dementor's name.</summary>
            public override void DestroyAttachedEffects(DementorBoss self)
            {
                foreach (var A in self.AllActors<HP.Game.HP3.Engine.Emitter>(self.ObjectName).ToList()) A.Destroy();
            }

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>Begin: 0.1-0.7 s; the death sounds; the death effect; the attached effects; Destroy.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DementorBoss)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(self.RandRange(0.1f, 0.7f));
                        return 1;
                    case 1:
                        self.PlaySnd("Creatures.dementor_scream", 100f, self.RandRange(0.9f, 1.1f));
                        self.PlaySnd("Creatures.dementor_suck01", 100f, self.RandRange(0.9f, 1.1f));
                        self.PlaySnd("Creatures.mbom_page_death01", 100f, 0.5f);
                        self.Rand(3);   // the three cases play the same explosion
                        self.PlaySnd("Creatures.dementor_explode01", 9000f, self.RandRange(0.8f, 1f), 800f);
                        switch (self.Rand(4))   // case 3 plays no puff
                        {
                            case 0: self.PlaySnd("Creatures.dementor_deathpuff01", 10000f, self.RandRange(0.8f, 1f), 1000f); break;
                            case 1: self.PlaySnd("Creatures.dementor_deathpuff02", 10000f, self.RandRange(0.8f, 1f), 1000f); break;
                            case 2: self.PlaySnd("Creatures.dementor_deathpuff03", 10000f, self.RandRange(0.8f, 1f), 1000f); break;
                        }
                        self.Spawn(typeof(DementorDeathEffect));
                        self.DestroyAttachedEffects();
                        self.Destroy();
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
