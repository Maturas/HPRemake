using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

// Hero damage (coordinator, after hp3fb's HUD trigger): HGame.HPHeroPawn.TakeDamage 160 -> Engine.Pawn.TakeDamage 1410 (HP3's
// UE2 Engine), PlayHurtSound 420, HPPawn.DoKnockBack 99 / AnimEnd(22) 74 (the knock-back channel), HPHeroPawn.Died 425 and
// state stateHeroDying 850, KWPawn.KillPawn 1371 / HPHeroPawn.KillPawn 121, the controllers' WasKilledBy.
// **Not the original (labelled):**
// * Engine.Pawn.TakeDamage: Controller.SameTeamAs is taken as false (no teams in HP3: only instigatedBy == self scales the
//   momentum); GameInfo.ReduceDamage keeps the damage (no neutral zone, god mode or armour reached); PlayHit's damage
//   effects/emitters and PlayTakeHit's DamageType sound are not played (none of HP3's damage types used here sets one; not
//   traced); MakeNoise and ChunkUp (damage while already dead) are not modelled; Controller.NotifyTakeHit is
//   damageAttitudeTo, empty in Controller and not overridden in kwGame/HGame.
// * Pawn.AddVelocity: PHYS_Ladder (HP.Sim has no ladder physics) is not checked; Controller.SetFall is empty.
// * The knock-back channel 22 is blended from KWPawn.TAKEHITBONE, which the shipped defaults set to the name "'" (no such
//   bone). **Uncertain:** taken as UE2 SetBlendParams' fall-back to bone 0 (the whole skeleton); the stage carries no bone
//   name and the sim/presentation read that as the root bone.
// * stateHeroDying ends in HPHeroController.LoadLastSavegame: the session restores the party's checkpoint.
// * Harry uses the shared hero death path for lethal frost damage during the Dementor encounter.
namespace HP.Game.HP3.kwGame
{
    public partial class KWPawn
    {
        /// <summary>Engine.Pawn.TakeDamage (HP3 Engine.u, UE2; see the file note for what is not modelled).</summary>
        public virtual void EnginePawnTakeDamage(int Damage, Pawn instigatedBy, Vector HitLocation, Vector Momentum, Name DamageType)
        {
            if (DamageType.IsNone) DamageType = "DamageType";
            bool bAlreadyDead = Health <= 0;
            if (Physics == EPhysics.PHYS_Walking) Momentum.Z = Math.Max(Momentum.Z, 0.4f * VSize(Momentum));
            if (instigatedBy == this) Momentum *= 0.6f;
            Momentum = Momentum / (Mass != 0f ? Mass : 1f);
            int actualDamage = Damage;   // Level.Game.ReduceDamage
            Health -= actualDamage;
            if (HitLocation == Vector.Zero) HitLocation = Location;
            if (bAlreadyDead) return;   // Warn + ChunkUp
            if (Health <= 0)
            {
                Died(instigatedBy, DamageType, HitLocation);   // Killer = instigatedBy.GetKillerController()
            }
            else
            {
                EnginePawnAddVelocity(Momentum);
            }
        }

        /// <summary>Engine.Pawn.AddVelocity (UE2).</summary>
        public virtual void EnginePawnAddVelocity(Vector NewVelocity)
        {
            if (NewVelocity == Vector.Zero) return;   // bIgnoreForces: false on the heroes
            if (Physics == EPhysics.PHYS_Walking || Physics == EPhysics.PHYS_Spider && NewVelocity.Z > DefaultFloat("JumpZ", JumpZ))
                SetPhysics(EPhysics.PHYS_Falling);
            if (Velocity.Z > 380f && NewVelocity.Z > 0f) NewVelocity.Z *= 0.5f;
            Velocity += NewVelocity;
        }

        /// <summary>kwGame.KWPawn.KillPawn: TakeDamage(10000, self, 0, 0, None).</summary>
        public virtual void Global_KillPawn() => TakeDamage(10000, this, Vector.Zero, Vector.Zero, Name.None);
    }

    public partial class KWAIController
    {
        /// <summary>kwGame.KWAIController.WasKilledBy: GotoState('').</summary>
        public virtual void WasKilledBy(Controller Other) => GotoState(Name.None);
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class HPPawn
    {
        public override bool Global_CanDoPickupActor() => !IsDoingKnockBack();

        public const int KnockBackChannel = 22;

        // The knock-back channel (22): plain fields (snapshot).
        public Name KbSeq;
        public float KbFrame, KbRate, KbLast, KbAlpha, KbTarget, KbInterval;
        public bool KbEnded;

        /// <summary>HGame.HPPawn.DoKnockBack: channel 22 at alpha 0 from TAKEHITBONE unless it already plays the knock-back;
        /// KnockBackAnimName at 0.6-0.7 on it, blended in over 0.2-0.3 s; bIsDoingKnockBack.</summary>
        public virtual void DoKnockBack()
        {
            if (KbSeq != KnockBackAnimName) { KbAlpha = KbTarget = 0f; KbInterval = 0f; }
            KbPlayAnim(KnockBackAnimName, RandRange(0.6f, 0.7f));
            KbBlendToAlpha(1f, RandRange(0.2f, 0.3f));
            bIsDoingKnockBack = true;
        }

        void KbPlayAnim(Name sequence, float rate)
        {
            if (sequence.IsNone || XLevel?.Anims == null || !XLevel.Anims.TryGetSequence(Mesh, sequence, out var info) || info.NumFrames <= 0) return;
            KbSeq = sequence;
            KbFrame = 0f;
            KbRate = rate * info.Rate / info.NumFrames;
            KbLast = 1f - 1f / info.NumFrames;
            KbEnded = false;
        }

        void KbBlendToAlpha(float alpha, float time)
        {
            KbTarget = Math.Clamp(alpha, 0f, 1f);
            if (time <= 0f) { KbAlpha = KbTarget; KbInterval = 0f; }
            else KbInterval = time;
        }

        /// <summary>HGame.HPPawn.AnimEnd(22): the channel blends out over 0.2-0.3 s at frame 0; the knock-back is over.</summary>
        public virtual void KnockBackAnimEnd()
        {
            KbBlendToAlpha(0f, RandRange(0.2f, 0.3f));
            KbFrame = 0f;
            bIsDoingKnockBack = false;
        }

        /// <summary>Advances the knock-back channel (USkeletalMeshInstance::UpdateAnimation for channel 22): the alpha, the
        /// frame, the sequence's notifies, AnimEnd(22) once at the end of the (non-looping) animation.</summary>
        public override void Ue2TickExtraChannels(float dt)
        {
            base.Ue2TickExtraChannels(dt);
            if (KbInterval > 0f)
            {
                float f = Math.Min(dt / KbInterval, 1f);
                KbAlpha += (KbTarget - KbAlpha) * f;
                KbInterval -= dt;
                if (KbInterval <= 0f) { KbAlpha = KbTarget; KbInterval = 0f; }
            }
            if (KbSeq.IsNone || KbEnded || KbRate <= 0f) return;
            float old = KbFrame, now = old + KbRate * dt;
            if (XLevel?.Anims != null && XLevel.Anims.TryGetSequence(Mesh, KbSeq, out var info) && info.Notifys != null)
                foreach (var n in info.Notifys)
                    if (n.Time > old && n.Time <= now) { AnimNotify(n.Function); if (bDeleteMe) return; }
            if (KbFrame != old || KbEnded) return;   // a notify changed the channel
            if (now >= KbLast)
            {
                KbFrame = KbLast;
                KbEnded = true;
                KnockBackAnimEnd();
            }
            else KbFrame = now;
        }

        /// <summary>The knock-back channel as a blend stage (stage 22, after the cast channels 12 and 14); no bone name =
        /// the root (see the file note).</summary>
        public override void Ue2DrawnBlendStages(System.Collections.Generic.List<Ue2BlendStage> into)
        {
            base.Ue2DrawnBlendStages(into);
            if (!KbSeq.IsNone && KbAlpha > 0f)
                into.Add(new Ue2BlendStage { Bone = Name.None, Sequence = KbSeq, Frame = KbFrame, Alpha = KbAlpha, Stage = KnockBackChannel });
        }
    }

    public partial class HPHeroPawn
    {
        /// <summary>HGame.HPHeroPawn.TakeDamage: none with the cheat or bTakesDamage off, or from falling ('fell'); the
        /// health portraits show (FadeHudItem(0)); dementor frost takes the health straight (death at 0); else nothing for
        /// 3 s after TakeNoDamageTime or while controlling a creature; a living hero stops casting and, unless already
        /// knocked back, takes Engine.Pawn's damage, says a hurt line and is knocked back when still alive and interruptible.</summary>
        public override void Global_TakeDamage(int Damage, Pawn instigatedBy, Vector HitLocation, Vector Momentum, Name DamageType)
        {
            if (!bTakesDamageCheat || !bTakesDamage) return;
            if (DamageType == "fell") return;
            Hp3Game.HudOf(Hp3Game.GetHeroController(XLevel))?.FadeHudItem(0);
            if (DamageType == "DementorFrostDamage")
            {
                Health -= Damage;
                if (Health <= 0) Died(instigatedBy, DamageType, Location);
                return;
            }
            if (Level.TimeSeconds - TakeNoDamageTime < 3f) return;
            if (IsControllingCreature() && aControlledCreature != null) return;
            if (Health > 0)
            {
                StopCasting();
                if (!IsDoingKnockBack())
                {
                    EnginePawnTakeDamage(Damage, instigatedBy, HitLocation, Momentum, DamageType);
                    PlayHurtSound();
                    if (Health > 0 && StateIsInterruptible()) DoKnockBack();
                }
            }
        }

        /// <summary>HGame.HPHeroPawn.PlayHurtSound: a random hurt line (DeliverRandomDialog(HurtSounds_String, true)).</summary>
        public virtual void PlayHurtSound() => DeliverRandomDialog(HurtSounds_String, true);

        /// <summary>HGame.HPHeroPawn.KillPawn: Died(None, None, Location).</summary>
        public override void Global_KillPawn() => Died(null, Name.None, Location);

        /// <summary>HGame.HPHeroPawn.Died: health 0, the controller's WasKilledBy, a boss is told (not ported: no boss on
        /// the ported maps), falling, stateHeroDying.</summary>
        public override void Global_Died(Pawn Killer, Name damageType, Vector HitLocation)
        {
            Health = 0;
            DropCarryingActor();
            if (Controller is KWHeroController hc) hc.WasKilledBy(Killer?.Controller);
            else if (Controller is KWAIController ai) ai.WasKilledBy(Killer?.Controller);
            if (aBoss != null || !bIsMainPlayer && (Level.PlayerHeroActor as KWPawn)?.aBoss != null)
                Unported.Call("HGame.HPHeroPawn.Died(BossPawn.HeroKilled)");
            SetPhysics(EPhysics.PHYS_Falling);
            GotoState("stateHeroDying");
        }

        /// <summary>HGame.HPHeroPawn.PlayDying: PlayAnim('faint', 0.9-1.1, 0.35).</summary>
        public override void PlayDying(Name DamageType, Vector HitLoc) => PlayAnim("faint", RandRange(0.9f, 1.1f), 0.35f);

        public partial class stateHeroDying
        {
            public override void BeginState(Actor self) => ((HPHeroPawn)self).StopCasting();
            public override bool canCast(HPCharacter self) => false;
            public override bool CanCastAim(HPCharacter self) => false;
            public override void DoPreRetractum(HPHeroPawn self, Actor Other) { }
            public override bool SaveOnTouchingSavePoint(KWPawn self) => false;

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>stateHeroDying Begin: no focus, looking ahead; no acceleration, only the vertical speed; the
            /// channels tween out; the faint animation; a second; then request the last checkpoint.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (HPHeroPawn)a;
                switch (pc)
                {
                    case 0:
                        if (self.Controller != null)
                        {
                            self.Controller.Focus = null;
                            self.Controller.FocalPoint = self.Location + self.Rotation.Vector() * 10000f;
                        }
                        self.Acceleration = Vector.Zero;
                        self.Velocity = new Vector(0f, 0f, self.Velocity.Z);
                        self.TweenOutAnimChannels(0.2f);
                        self.PlayDying(Name.None, Vector.Zero);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.Sleep(1f);
                        return 2;
                    case 2:
                        (Hp3Game.GetHeroController(self.XLevel) as HPHeroController)?.LoadLastSavegame();
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
