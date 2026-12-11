using System;
using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;
using AnimGroup = HP.Game.HP3.Core.Object.AnimGroup;
using SoundGroup = HP.Game.HP3.Core.Object.SoundGroup;

// hp3content10 (H3.19): the creature AI framework — HGame.Creatures (work/hp3/src/HGame/Creatures.uc: the decision
// states DefaultState, CombatMove, Advancing, Retreating, the attack sequence PreAttack → Attack → PostAttack and the melee
// one, TakeHit, StartDying; senses, likes/hates/fears, retreat and safe-point helpers), HGame.HPCreatures (spell and melee
// attacks), HGame.GroundCreatureController (StateCreatureMoving: the per-tick decision loop that turns the creature's goal
// into moves, with stall detection) and KWPawn.PlayFX (Actor.PlayFX's animation part).
//
// Not the original (labelled):
//  * Scope: Creatures.PostBeginPlay, Tick, Trigger and TakeDamage are written out as CreaturesPostBeginPlay/CreaturesTick/
//    CreaturesTrigger/CreaturesTakeDamage and dispatched for HPCreatures (the salamanders) only. The other creature
//    classes (imps, poxies, fire crabs, dementors, bundimuns, gnomes …) keep the behaviour their own ports give them
//    (several of them do not call Creatures' bodies yet); switching them over is a separate change with its own tests.
//    CreatureController.PreBeginPlay/Init stay unported (H3.15: their Super calls change the chapter 1 fire crabs); the
//    controller's Creature link is set by CreatureController.Possess.
//  * Animation channels: HP.Sim plays the main channel only. PlayFX plays on the pawn's main channel; the
//    AnimBlendToAlpha(ActionAnimationChannel …) blends are not modelled; FinishAnim(PlayFX(…)) waits for that animation
//    when PlayFX played one (a channel that plays nothing finishes at once, as the original).
//  * Actor.fDefaultAnimRate / fDefaultTweenTime are not HP.Sim fields: Creatures keeps its own copies (Actor default 1,
//    Creatures default 0.2; RandomlyChangeAtts scales them as the script).
//  * Sounds (PlayFX's sound groups, playHitSound): the random picks are drawn as the script (Rand, RandRange) and the
//    sound is played through PlaySound (presentation).
//  * RadiusActors = the level's actors in list order within the radius of the creature's location.
namespace HP.Game.HP3.kwGame
{
    public partial class KWPawn
    {
        /// <summary>Not the original (see Creatures.cs): the animation PlayFX last started (None when it played none) —
        /// FinishAnim(PlayFX(…)) waits only for that.</summary>
        public Name LastPlayFXAnim;

        /// <summary>Actor.fDefaultAnimRate (not an HP.Sim field; Actor default 1).</summary>
        public virtual float PlayFXDefaultRate => 1f;
        /// <summary>Actor.fDefaultTweenTime (not an HP.Sim field; Actor default 0).</summary>
        public virtual float PlayFXDefaultTween => 0f;

        /// <summary>
        /// KWPawn.PlayFX: a localized dialog line of the picked sound group (none on the creatures that use this), then
        /// Actor.PlayFX: a random sound group played with its volume/radius/pitch (else the transient ones; pitch range
        /// 0.8–1.2 when unset); the group's animation if the mesh has it, at its rate (else fDefaultAnimRate) and tween
        /// (else fDefaultTweenTime), looped when bLoop. Returns DefaultAnimChannel.
        /// </summary>
        public virtual int PlayFX(AnimGroup anim = default, List<SoundGroup> sounds = default)
        {
            if (sounds != null && sounds.Count > 0)
            {
                var sndgrp = sounds[Rand(sounds.Count)];
                float fVolume = sndgrp.Volume <= 0f ? TransientSoundVolume : sndgrp.Volume;
                float fRadius = sndgrp.Radius <= 0f ? TransientSoundRadius : sndgrp.Radius;
                float fPitch = sndgrp.Pitch <= 0f ? TransientSoundPitch : sndgrp.Pitch;
                var pRange = sndgrp.PitchRange;
                if (pRange.Min <= 0f && pRange.Max <= 0f) { pRange.Min = 0.8f; pRange.Max = 1.2f; }
                float pitch = fPitch * RandRange(pRange.Min, pRange.Max);
                // H3.CHK: UE2's pitch is a float, 1 = normal (TransientSoundPitch 1.0): passed as is. Was pitch / 64 (HP1's
                // byte rule), which the device clamped to 0.5 — every PlayFX sound an octave low and twice as long.
                if (!sndgrp.Sound.IsNone) PlaySound(sndgrp.Sound, (byte)sndgrp.slot, fVolume, false, fRadius, pitch);
            }
            LastPlayFXAnim = Name.None;
            if (!anim.anim.IsNone && HasAnim(anim.anim))
            {
                float fRate = anim.rate <= 0f ? PlayFXDefaultRate : anim.rate;
                float fTweenTime = anim.tweenTime <= 0f ? PlayFXDefaultTween : anim.tweenTime;
                if (anim.bLoop) LoopAnim(anim.anim, fRate, fTweenTime);
                else PlayAnim(anim.anim, fRate, fTweenTime);
                LastPlayFXAnim = anim.anim;
            }
            return 0;   // DefaultAnimChannel (a per-class field; channels not modelled)
        }

        /// <summary>The latent FinishAnim(PlayFX(…)) of state code: waits when PlayFX started an animation (see the file
        /// note). True when a latent wait was started.</summary>
        public bool FinishPlayFX()
        {
            if (LastPlayFXAnim.IsNone || AnimSequence != LastPlayFXAnim) return false;
            FinishAnim();
            return true;
        }

        /// <summary>
        /// H3.CHK round 3: Actor.PlayFX's sound part for the PlayFX calls whose sounds were left out of a port (the
        /// Avifor/Lapifor creatures: possessed, flaps, coast, land, jump, shoot …) — the same group pick, volume, radius
        /// and pitch rule as <see cref="PlayFX"/>. **Not the original (labelled):** the picks are drawn from
        /// <see cref="FxRandom"/> (H3.CHK's rule for presentation calls ported after the routes), not the game's stream.
        /// </summary>
        public void PlayFXSoundFx(List<SoundGroup> sounds, int salt) => Hp3Game.PlayFXSoundFx(this, sounds, salt);
    }

    public static partial class Hp3Game
    {
        /// <summary>Actor.PlayFX's sound part on any actor, FxRandom picks (see <see cref="KWPawn.PlayFXSoundFx"/>).</summary>
        public static void PlayFXSoundFx(Actor a, List<SoundGroup> sounds, int salt)
        {
            if (a == null || sounds == null || sounds.Count == 0) return;
            var fx = new FxRandom(a, salt);
            var sndgrp = sounds[fx.Rand(sounds.Count)];
            float fVolume = sndgrp.Volume <= 0f ? a.TransientSoundVolume : sndgrp.Volume;
            float fRadius = sndgrp.Radius <= 0f ? a.TransientSoundRadius : sndgrp.Radius;
            float fPitch = sndgrp.Pitch <= 0f ? a.TransientSoundPitch : sndgrp.Pitch;
            var pRange = sndgrp.PitchRange;
            if (pRange.Min <= 0f && pRange.Max <= 0f) { pRange.Min = 0.8f; pRange.Max = 1.2f; }
            float pitch = fPitch * fx.RandRange(pRange.Min, pRange.Max);
            if (!sndgrp.Sound.IsNone) a.PlaySound(sndgrp.Sound, (byte)sndgrp.slot, fVolume, false, fRadius, pitch);
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class Creatures
    {
        /// <summary>Actor.fDefaultAnimRate on a creature (Actor default 1; scaled by RandomlyChangeAtts).</summary>
        public float fDefaultAnimRate = 1f;
        /// <summary>Actor.fDefaultTweenTime on a creature (Creatures default 0.2; scaled by RandomlyChangeAtts).</summary>
        public float fDefaultTweenTime = 0.2f;
        public override float PlayFXDefaultRate => fDefaultAnimRate;
        public override float PlayFXDefaultTween => fDefaultTweenTime;

        static bool ChildOfType(Type a, Type b) => a != null && b != null && b.IsAssignableFrom(a);
        static Vector LocOf(Actor a) => a != null ? a.Location : Vector.Zero;   // None.Location reads (0,0,0)

        public virtual void Global_AlterGoalTarget(ref Actor GoalTarget, ref Vector GoalPoint) { }

        /// <summary>Creatures.AlterMoveTarget: a move target or point that is not a safe move point is dropped.</summary>
        public virtual void Global_AlterMoveTarget(ref Actor MoveTarget, ref Vector movePoint)
        {
            if (MoveTarget != null && !IsSafeMovePoint(MoveTarget.Location))
            {
                MoveTarget = null;
                return;
            }
            if (MoveTarget == null && !movePoint.IsZero() && !IsSafeMovePoint(movePoint)) movePoint = Vector.Zero;
        }

        public virtual void Global_AlterTurnTo(ref Actor FocusTarget, ref Vector FocusPoint) { }

        /// <summary>Creatures.HandleStall: back to the default state; handled.</summary>
        public virtual bool Global_HandleStall()
        {
            GotoState(DefaultStateName);
            return true;
        }

        public virtual bool Global_CanMove() => bMoveAround;
        public virtual bool CanMoveToRetreat() => CanMove() && FRand() <= fChanceIRetreat;
        public virtual bool CanMoveToAdvance() => CanMove() && FRand() <= fChanceIAdvance;
        public virtual bool StopMovingIfNoMoveDest() => true;
        public virtual bool Global_ConstantlyUpdateGoal() => true;
        public virtual bool CanFly() => bCanFly;

        /// <summary>Creatures.CanAttack: the attack timer is up and the enemy within fAttackRange.</summary>
        public virtual bool Global_CanAttack(Actor Enemy) => fTimeSinceLastAttack >= TimeBetweenAttacks && VSize(LocOf(Enemy) - Location) < fAttackRange;

        /// <summary>Creatures.CanMeleeAttack: CanAttack and the (field) Enemy within fMeleeAttackRange.</summary>
        public virtual bool CanMeleeAttack(Actor Other) => CanAttack(Other) && VSize(LocOf(Enemy) - Location) < fMeleeAttackRange;

        public virtual bool CanAttackIfAdvance(Actor Enemy) => fTimeSinceLastAttack >= TimeBetweenAttacks;
        public virtual bool CanDefend(Actor Enemy) => false;

        /// <summary>Creatures.CanSense: within fSenseRadius and not hidden.</summary>
        public virtual bool CanSense(Actor Other) => Other != null && VSize(Location - Other.Location) < fSenseRadius && !Other.bHidden;

        IEnumerable<Actor> RadiusActors(float radius)
        {
            foreach (var A in XLevel.Actors)
                if (A != null && !A.bDeleteMe && VSize(A.Location - Location) < radius) yield return A;
        }

        /// <summary>Creatures.FindSourceOfInterest: the enemy if sensed, else the first feared, then hated, then liked
        /// actor within fSenseRadius that it senses; None.</summary>
        public virtual Actor FindSourceOfInterest()
        {
            if (Enemy != null && CanSense(Enemy)) return Enemy;
            foreach (var A in RadiusActors(fSenseRadius)) if (Feared(A) && CanSense(A)) return A;
            foreach (var A in RadiusActors(fSenseRadius)) if (Hated(A) && CanSense(A)) return A;
            foreach (var A in RadiusActors(fSenseRadius)) if (Liked(A) && CanSense(A)) return A;
            return null;
        }

        public virtual bool Feared(Actor A)
        {
            if (A == null) return false;
            for (int i = 0; i < ThingsIFear.Count; i++) if (ChildOfType(A.GetType(), ThingsIFear[i])) return true;
            return false;
        }

        public virtual bool Hated(Actor A)
        {
            if (A == null || ThingsIHate.Count <= 0) return false;
            for (int i = 0; i < ThingsIHate.Count; i++) if (ThingsIHate[i] != null && ChildOfType(A.GetType(), ThingsIHate[i])) return true;
            return false;
        }

        public virtual bool Liked(Actor A)
        {
            if (A == null) return false;
            for (int i = 0; i < ThingsILike.Count; i++) if (ChildOfType(A.GetType(), ThingsILike[i])) return true;
            return false;
        }

        static Vector MirrorVectorByNormal(Vector v, Vector n) => v - n * (2f * Dot(v, n));

        /// <summary>Creatures.FindRetreatLocation: away from the feared spot (with a random sideways skew), mirrored off a
        /// wall within two radii; backwards, else left, else right when that point is a safe move point; else none.</summary>
        public virtual Vector FindRetreatLocation(Vector vFearedSpot)
        {
            float fDistMod = GroundSpeed;
            for (int i = 0; i < 1 && vCurrentRetreatDir.IsZero(); i++)
            {
                if (vCurrentRetreatDir.IsZero())
                {
                    float rx = 1f + FRand(), ry = 1f + FRand();
                    var d = Location - vFearedSpot;
                    vCurrentRetreatDir = Normal(new Vector(d.X * rx, d.Y * ry, 0f));
                }
                if (Trace(out _, out _, vCurrentRetreatDir * CollisionRadius * 2f + Location, Location, true) != null)
                {
                    vCurrentRetreatDir = MirrorVectorByNormal(vCurrentRetreatDir, Normal(Location - vFearedSpot));
                    if (Trace(out _, out _, vCurrentRetreatDir * CollisionRadius * 2f + Location, Location, true) != null)
                        vCurrentRetreatDir = Vector.Zero;
                }
                var direction = vCurrentRetreatDir;
                if (IsSafeMovePoint(FindSafeZ(Location + direction * fDistMod)))
                {
                    vCurrentRetreatDir = Location + direction * fDistMod;
                    return vCurrentRetreatDir;
                }
                direction = Normal(Vector.Cross(direction, new Vector(0f, 0f, 1f)));
                if (IsSafeMovePoint(FindSafeZ(Location + direction * fDistMod)))
                {
                    vCurrentRetreatDir = Location + direction * fDistMod;
                    return vCurrentRetreatDir;
                }
                direction = -direction;
                if (IsSafeMovePoint(FindSafeZ(Location + direction * fDistMod)))
                {
                    vCurrentRetreatDir = Location + direction * fDistMod;
                    return vCurrentRetreatDir;
                }
                vCurrentRetreatDir = Vector.Zero;
            }
            return vCurrentRetreatDir;
        }

        /// <summary>Creatures.FindSafeZ: the floor under <paramref name="in"/> (a trace 10000 down, actors too) raised by
        /// the collision height; (0,0,0) when nothing is hit.</summary>
        public virtual Vector FindSafeZ(Vector @in)
        {
            var A = Trace(out var HitLocation, out _, @in + new Vector(0f, 0f, -10000f), @in, true);
            return A != null ? HitLocation + new Vector(0f, 0f, CollisionHeight) : Vector.Zero;
        }

        /// <summary>Creatures.IsSafeMovePoint: nothing static or world geometry on the way (TraceActors with extent
        /// (0, CollisionRadius, 0)).</summary>
        public virtual bool IsSafeMovePoint(Vector movePoint)
        {
            foreach (var h in TraceActors(movePoint, Location, new Vector(0f, CollisionRadius, 0f)))
                if (h.Actor != null && (h.Actor.bStatic || h.Actor.bWorldGeometry)) return false;
            return true;
        }

        public virtual void Global_StartAttack(Actor toAttack) { }

        public virtual void StartAdvance(Actor toAttack)
        {
            Enemy = toAttack;
            GotoState("Advancing");
        }

        public virtual void StartRetreat(Actor Feared)
        {
            Enemy = Feared;
            GotoState("Retreating");
        }

        public virtual void Global_DoAttack(Actor Other) { }
        public virtual void StartDefend(Actor Attacker) { }

        /// <summary>Creatures.BeginState: a first decision in the new state.</summary>
        public override void Global_BeginState() => MakeDecision(0f);
        public override void Global_EndState() { }

        /// <summary>Creatures.PostBeginPlay (scoped, see the file note): the random seed and attributes, Super (HPPawn's),
        /// the AI controller.</summary>
        internal void CreaturesPostBeginPlay()
        {
            myRandSeed = FRand();
            RandomlyChangeAtts(myRandSeed);
            HPPawnPostBeginPlay();
            CreateKWAIController();
        }

        /// <summary>Creatures.RandomlyChangeAtts: size (draw scale, collision), per-axis scale, speeds and animation rate,
        /// attack range and timer; a random skin tint (presentation: drawn, not applied).</summary>
        public virtual void RandomlyChangeAtts(float randSeed)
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
            fDefaultAnimRate *= speedModifier;
            fDefaultTweenTime *= speedModifier;
            fAttackRange *= RandRange(0.8f, 1.2f);
            TimeBetweenAttacks *= RandRange(0.8f, 1.2f);
            if (RandColorRange.Min != 1f || RandColorRange.Max != 1f)
            {
                RandRange(RandColorRange.Min, RandColorRange.Max);
                RandRange(RandColorRange.Min, RandColorRange.Max);
                RandRange(RandColorRange.Min, RandColorRange.Max);
            }
        }

        /// <summary>Creatures.Tick (scoped, see the file note): Super (KWPawn's), the attack timer, MakeDecision.</summary>
        internal void CreaturesTick(float dtime)
        {
            KWPawnTick(dtime);
            fTimeSinceLastAttack += dtime;
            MakeDecision(dtime);
        }

        /// <summary>Creatures.Trigger (scoped): the controller is triggered; DefaultTriggerState.</summary>
        internal void CreaturesTrigger(Actor Other, Pawn inst)
        {
            Controller?.Trigger(Other, inst);
            if (!DefaultTriggerState.IsNone) GotoState(DefaultTriggerState);
        }

        /// <summary>Creatures.TakeDamage (scoped): StartDying when out of health, else TakeHit.</summary>
        internal void CreaturesTakeDamage()
        {
            if (Health <= 0) GotoState("StartDying");
            else GotoState("TakeHit");
        }

        public virtual void TargetLost() => GotoState(DefaultStateName);

        /// <summary>Creatures.playHitSound: one of the set hit sounds (volume 0.6–1, pitch 0.8–1.2).</summary>
        public virtual void playHitSound()
        {
            int numSounds = 0;
            for (int i = 0; i < 3; i++)
            {
                if (HitSound[i].IsNone) break;
                numSounds++;
            }
            if (numSounds > 0)
            {
                var s = HitSound[Rand(numSounds)];
                float vol = RandRange(0.6f, 1f);
                PlaySound(s, SoundSlot.None, vol, false, null, RandRange(0.8f, 1.2f));
            }
        }

        public virtual void Global_WingFlap() { }
        public virtual void Global_EndPossess(bool bEndNow, Actor Other) { }

        // ---- shared bodies of the states that extend another state of this class (the scaffold does not model
        // "state B extends A" within a class: B's functions call A's here).

        internal void CombatMove_BeginState()
        {
            Global_BeginState();   // Super.BeginState: the global one
            // AnimBlendToAlpha(ActionAnimationChannel, 0, fTimeToBlendActionChannel): not modelled (file note)
        }

        internal void CombatMove_MakeDecision(float dtime)
        {
            if (Enemy == null)
            {
                GotoState(DefaultStateName);
                return;
            }
            if (CanAttack(Enemy) || (CanMoveToAdvance() && CanAttackIfAdvance(Enemy)))
            {
                StartAdvance(Enemy);
                return;
            }
            if (CanDefend(Enemy)) { StartDefend(Enemy); return; }
            if (CanMoveToRetreat()) { StartRetreat(Enemy); return; }
            GotoState(DefaultStateName);
        }

        internal void Retreating_BeginState()
        {
            CombatMove_BeginState();
            if (!IsInState("Retreating")) return;
            vCurrentRetreatDir = Vector.Zero;
            PlayFX(RetreatAnim, RetreatSounds);
        }

        internal void AttackTurnTo(ref Actor FocusTarget, ref Vector FocusPoint)
        {
            if (Target != null) FocusTarget = Target;
            else if (Enemy != null) FocusTarget = Enemy;
            FocusPoint = Location + Rotation.Vector() * 1000f;
        }

        public partial class Idle
        {
            /// <summary>Idle.Trigger: FromIdleTriggerState, else DefaultTriggerState.</summary>
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                var c = (Creatures)self;
                if (!c.FromIdleTriggerState.IsNone) c.GotoState(c.FromIdleTriggerState);
                else if (!c.DefaultTriggerState.IsNone) c.GotoState(c.DefaultTriggerState);
            }
        }

        public partial class DefaultState
        {
            /// <summary>DefaultState.MakeDecision: a sensed enemy → advance; else the source of interest: feared →
            /// retreat, hated → advance.</summary>
            public override void MakeDecision(Creatures self, float dtime)
            {
                if (self.Enemy != null && self.CanSense(self.Enemy))
                {
                    self.StartAdvance(self.Enemy);
                    return;
                }
                self.CurrentInterest = self.FindSourceOfInterest();
                if (self.Feared(self.CurrentInterest)) { self.StartRetreat(self.CurrentInterest); return; }
                if (self.Hated(self.CurrentInterest)) { self.StartAdvance(self.CurrentInterest); return; }
            }
        }

        public partial class CombatMove
        {
            public override void BeginState(Actor self) => ((Creatures)self).CombatMove_BeginState();
            public override void MakeDecision(Creatures self, float dtime) => self.CombatMove_MakeDecision(dtime);
        }

        public partial class Advancing
        {
            /// <summary>Advancing.BeginState: CombatMove's, the advance animation and sounds.</summary>
            public override void BeginState(Actor self)
            {
                var c = (Creatures)self;
                c.CombatMove_BeginState();
                if (!c.IsInState("Advancing")) return;
                c.PlayFX(c.AdvanceAnim, c.AdvanceSounds);
            }

            /// <summary>Advancing.MakeDecision: CombatMove's; in attack range → StartAttack.</summary>
            public override void MakeDecision(Creatures self, float dtime)
            {
                self.CombatMove_MakeDecision(dtime);
                if (self.CanAttack(self.Enemy)) self.StartAttack(self.Enemy);
            }

            /// <summary>Advancing.StartAttack: melee in melee range, else a ranged attack unless the melee bias wins.</summary>
            public override void StartAttack(Creatures self, Actor toAttack)
            {
                if (self.CanMeleeAttack(toAttack)) self.GotoState("PreMeleeAttack");
                else if (self.FRand() > self.fMeleeBias) self.GotoState("PreAttack");
                self.Enemy = toAttack;
                self.Target = toAttack;
            }

            /// <summary>Advancing.AlterGoalTarget: the enemy when it may advance, else no goal and the default state.</summary>
            public override void AlterGoalTarget(Creatures self, ref Actor GoalTarget, ref Vector GoalPoint)
            {
                if (self.CanMoveToAdvance() && self.Enemy != null) GoalTarget = self.Enemy;
                else
                {
                    GoalTarget = null;
                    GoalPoint = Vector.Zero;
                    self.GotoState(self.DefaultStateName);
                }
            }
        }

        /// <summary>The code of PreAttack/PreMeleeAttack: the pre-attack animation, then the attack (or TargetLost).</summary>
        internal static int PreAttackCode(Creatures self, int pc, AnimGroup anim, List<SoundGroup> sounds, string next)
        {
            switch (pc)
            {
                case 0:   // Begin: / prepare:
                    self.PlayFX(anim, sounds);
                    if (self.FinishPlayFX()) return 1;
                    goto case 1;
                case 1:   // Attack:
                    if (self.Target != null) self.GotoState(next);
                    else self.TargetLost();
                    return ActorState.Stop;
            }
            return ActorState.Stop;
        }

        static readonly string[] _preLabels = { "Begin", "Attack" };

        public partial class PreAttack
        {
            public override bool CanMove(Creatures self) => false;
            public override void AlterTurnTo(Creatures self, ref Actor FocusTarget, ref Vector FocusPoint) => self.AttackTurnTo(ref FocusTarget, ref FocusPoint);
            public override string[] Labels => _preLabels;
            public override int Code(Actor a, int pc) { var c = (Creatures)a; return PreAttackCode(c, pc, c.PreAttackAnim, c.PreAttackSounds, "Attack"); }
        }

        public partial class PreMeleeAttack
        {
            public override bool CanMove(Creatures self) => false;
            public override void AlterTurnTo(Creatures self, ref Actor FocusTarget, ref Vector FocusPoint) => self.AttackTurnTo(ref FocusTarget, ref FocusPoint);
            public override string[] Labels => _preLabels;
            public override int Code(Actor a, int pc) { var c = (Creatures)a; return PreAttackCode(c, pc, c.PreMeleeAttackAnim, c.PreMeleeAttackSounds, "MeleeAttack"); }
        }

        /// <summary>The code of Attack/MeleeAttack: the attack animation, DoAttack on the target (or TargetLost), the
        /// post-attack state.</summary>
        internal static int AttackCode(Creatures self, int pc, AnimGroup anim, List<SoundGroup> sounds, string next)
        {
            switch (pc)
            {
                case 0:
                    self.PlayFX(anim, sounds);
                    if (self.FinishPlayFX()) return 1;
                    goto case 1;
                case 1:
                    {
                        int fv = self.FrameVersion;
                        if (self.Target != null) self.DoAttack(self.Target);
                        else self.TargetLost();
                        if (self.FrameVersion != fv) return ActorState.Stop;
                        self.GotoState(next);
                        return ActorState.Stop;
                    }
            }
            return ActorState.Stop;
        }

        public partial class Attack
        {
            public override bool CanMove(Creatures self) => false;
            public override void AlterTurnTo(Creatures self, ref Actor FocusTarget, ref Vector FocusPoint) => self.AttackTurnTo(ref FocusTarget, ref FocusPoint);
            public override string[] Labels => _preLabels;
            public override int Code(Actor a, int pc) { var c = (Creatures)a; return AttackCode(c, pc, c.AttackAnim, c.AttackSounds, "PostAttack"); }
        }

        public partial class MeleeAttack
        {
            public override bool CanMove(Creatures self) => false;
            public override void AlterTurnTo(Creatures self, ref Actor FocusTarget, ref Vector FocusPoint) => self.AttackTurnTo(ref FocusTarget, ref FocusPoint);
            public override string[] Labels => _preLabels;
            public override int Code(Actor a, int pc) { var c = (Creatures)a; return AttackCode(c, pc, c.MeleeAttackAnim, c.MeleeAttackSounds, "PostMeleeAttack"); }
        }

        static readonly string[] _beginLabels = { "Begin" };

        internal static int PostAttackCode(Creatures self, int pc, AnimGroup anim, List<SoundGroup> sounds)
        {
            switch (pc)
            {
                case 0:
                    self.PlayFX(anim, sounds);
                    if (self.FinishPlayFX()) return 1;
                    goto case 1;
                case 1:
                    self.GotoState(self.DefaultStateName);
                    return ActorState.Stop;
            }
            return ActorState.Stop;
        }

        public partial class PostAttack
        {
            public override bool CanMove(Creatures self) => false;
            /// <summary>PostAttack.EndState: Super; the attack timer restarts.</summary>
            public override void EndState(Actor self) { var c = (Creatures)self; c.Global_EndState(); c.fTimeSinceLastAttack = 0f; }
            public override void AlterTurnTo(Creatures self, ref Actor FocusTarget, ref Vector FocusPoint) => self.AttackTurnTo(ref FocusTarget, ref FocusPoint);
            public override string[] Labels => _beginLabels;
            public override int Code(Actor a, int pc) { var c = (Creatures)a; return PostAttackCode(c, pc, c.PostAttackAnim, c.PostAttackSounds); }
        }

        public partial class PostMeleeAttack
        {
            public override bool CanMove(Creatures self) => false;
            public override void EndState(Actor self) { var c = (Creatures)self; c.Global_EndState(); c.fTimeSinceLastAttack = 0f; }
            public override void AlterTurnTo(Creatures self, ref Actor FocusTarget, ref Vector FocusPoint) => self.AttackTurnTo(ref FocusTarget, ref FocusPoint);
            public override string[] Labels => _beginLabels;
            public override int Code(Actor a, int pc) { var c = (Creatures)a; return PostAttackCode(c, pc, c.PostMeleeAttackAnim, c.PostMeleeAttackSounds); }
        }

        public partial class Retreating
        {
            /// <summary>Retreating.BeginState: CombatMove's, a fresh retreat direction, the retreat animation and sounds.</summary>
            public override void BeginState(Actor self) => ((Creatures)self).Retreating_BeginState();

            public override void MakeDecision(Creatures self, float dtime) => self.CombatMove_MakeDecision(dtime);

            /// <summary>Retreating.AlterGoalTarget: a retreat point from the enemy when it may retreat, else no goal and
            /// the default state.</summary>
            public override void AlterGoalTarget(Creatures self, ref Actor GoalTarget, ref Vector GoalPoint)
            {
                if (self.CanMoveToRetreat() && self.Enemy != null)
                {
                    GoalTarget = null;
                    GoalPoint = self.FindRetreatLocation(self.Enemy.Location);
                }
                else
                {
                    GoalTarget = null;
                    GoalPoint = Vector.Zero;
                    self.GotoState(self.DefaultStateName);
                }
            }
        }

        internal static int FxCode(Creatures self, int pc, AnimGroup anim, List<SoundGroup> sounds)
        {
            if (pc == 0)
            {
                self.PlayFX(anim, sounds);
                if (self.FinishPlayFX()) return 1;
            }
            return ActorState.Stop;
        }

        public partial class TakeHit
        {
            public override string[] Labels => _beginLabels;
            public override int Code(Actor a, int pc) { var c = (Creatures)a; return FxCode(c, pc, c.TakeHitAnim, c.TakeHitSounds); }
        }

        public partial class StartDying
        {
            public override string[] Labels => _beginLabels;
            public override int Code(Actor a, int pc) { var c = (Creatures)a; return FxCode(c, pc, c.DyingAnim, c.DyingSounds); }
        }
    }

    public partial class HPCreatures
    {
        // Creatures' PostBeginPlay/Tick/Trigger/TakeDamage, dispatched for this branch only (see the file note).
        public override void Global_PostBeginPlay() => CreaturesPostBeginPlay();
        public override void Global_Tick(float DeltaTime) => CreaturesTick(DeltaTime);
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => CreaturesTrigger(Other, EventInstigator);
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) => CreaturesTakeDamage();

        /// <summary>HPCreatures.OnHandleSpell: a spell it reacts to makes the caster its enemy (DefaultState).</summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy) => HPCreaturesOnHandleSpell(spell, vHitLocation, castedBy);

        /// <summary>The body of HPCreatures.OnHandleSpell (a subclass state's Super call reaches it directly).</summary>
        internal bool HPCreaturesOnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            if (base.Global_OnHandleSpell(spell, vHitLocation, castedBy))
            {
                Enemy = castedBy;
                GotoState("DefaultState");
                return true;
            }
            return false;
        }

        /// <summary>HPCreatures.doMeleeAttack: in melee range the target takes fMeleeDamage (Crushed), else a spell attack.</summary>
        public virtual void doMeleeAttack(Actor Other)
        {
            if (CanMeleeAttack(Other)) Other.TakeDamage(UScript.Int(fMeleeDamage), this, Other.Location, Velocity * Mass, "Crushed");
            else doSpellAttack(Other);
        }

        /// <summary>HPCreatures.doSpellAttack: AttackSpellClass from Location + vSpellOffset toward the target; a hit
        /// (FRand &lt; fAttackAccuracy) aims at the target, a miss two radii aside (a random direction mostly sideways);
        /// a projectile flies there in fTimeForSpellToHitTarget.</summary>
        public virtual void doSpellAttack(Actor Other)
        {
            var attackSpell = SpawnSpellEx(AttackSpellClass, Location + vSpellOffset, (Other.Location - Location).Rotation(), Other);
            fAttackAccuracy = Math.Clamp(fAttackAccuracy, 0f, 1f);
            float ftemp = FRand();
            ftemp = ftemp < fAttackAccuracy ? 0f : 1f;
            float ax = 0.3f - RandRange(0f, 0.6f);
            float ay = 2f - RandRange(0f, 4f);
            var vTemp = Normal(new Vector(ax, ay, 0f));
            vTemp = Other.Location + Normal(Rot(vTemp, (Other.Location - Location).Rotation())) * (2f * ftemp * Other.CollisionRadius);
            if (attackSpell is ProjectileSpell ps) ps.SetTrajToHitLoc(vTemp, fTimeForSpellToHitTarget);
        }

        public new partial class Attack
        {
            public override void DoAttack(Creatures self, Actor Other) => ((HPCreatures)self).doSpellAttack(Other);
        }

        public new partial class MeleeAttack
        {
            public override void DoAttack(Creatures self, Actor Other) => ((HPCreatures)self).doMeleeAttack(Other);
        }
    }

    public partial class GroundCreatureController
    {
        public virtual void Global_MakeDecision(float dtime) { }

        public partial class Inactive { }

        static readonly string[] _labels = { "Begin", "Move", "Wait", "stopAction" };

        /// <summary>
        /// state StateCreatureMoving extends KWAIController.StateMoving: StateMoving's BeginState/EndState/StartMoving/
        /// RestartSearchToGoal/SetGoal*/MoveToFailed (the shared Mv_ helpers) with its own decision loop: every tick (after
        /// fMinTimeBetweenDecisions) the creature's goal (DecideGoalTarget + Creature.AlterGoalTarget), reached goals,
        /// stall detection (no 2D progress for fTimeBeforeStall while wanting to move → Stalled → Creature.HandleStall),
        /// the move target (reachable goal or path, Creature.AlterMoveTarget → Destination) and the facing
        /// (Creature.AlterTurnTo). Not the original (labelled, as StateMoving's port): actorReachable/pointReachable are
        /// taken as true (the creatures move on open floors; FindPathToward is used only when unreachable).
        /// </summary>
        public partial class StateCreatureMoving
        {
            public override void BeginState(Actor self) => ((KWAIController)self).Mv_BeginState();
            public override void EndState(Actor self) => ((KWAIController)self).Mv_EndState();
            public override void SetGoalTarget(KWAIController self, Actor inGoalTarget) => self.Mv_SetGoalTarget(inGoalTarget);
            public override void SetGoalPoint(KWAIController self, Vector inGoalPoint) => self.Mv_SetGoalPoint(inGoalPoint);
            public override void RestartSearchToGoal(KWAIController self, bool bOnlySearch) => self.Mv_RestartSearchToGoal(bOnlySearch);
            public override void RestartSearchToGoalDelay(KWAIController self) => self.Mv_RestartSearchToGoalDelay();
            public override void StartMoving(KWAIController self) => self.Mv_StartMoving();
            public override void MoveToFailed(KWAIController self) => self.Mv_MoveToFailed();
            public override void NotifyOnEvent(KWAIController self, Name EventName) => self.Mv_NotifyOnEvent(EventName);

            /// <summary>ReachedDestination: never for (0,0,0), else StateMoving's.</summary>
            public override bool ReachedDestination(KWAIController self, Vector point) => !point.IsZero() && self.Mv_ReachedDestination(point);

            public override void MakeDecision(GroundCreatureController self, float Delta)
            {
                var Creature = self.Creature;
                var hero = self.Level.PlayerHeroActor;
                if (Creature != null && Creature.fRelevantDistance > 0f && hero != null && VSize(self.Pawn.Location - hero.Location) > Creature.fRelevantDistance) return;
                if (self.Pawn == null || Creature == null || self.Pawn.bDeleteMe)
                {
                    self.GotoState("Inactive");
                    return;
                }
                self.fTimeSinceLastDecision += Delta;
                if (self.fTimeSinceLastDecision < Creature.fMinTimeBetweenDecisions) return;
                self.fTimeSinceLastDecision = 0f;
                if (self.GoalTarget == null && self.GoalPoint.IsZero()) self.HasNoGoal();
                else if (Creature.ConstantlyUpdateGoal()) self.DecideGoalTarget();
                if (!self.IsInState("StateCreatureMoving")) return;
                if (self.GoalTarget != null)
                {
                    if (PawnReached(self.Pawn, self.GoalTarget)) self.GoalReached();
                }
                else if (self.ReachedDestination(self.GoalPoint)) self.GoalReached();
                if (!self.IsInState("StateCreatureMoving")) return;
                self.oldGoalTarget = self.GoalTarget;
                self.oldGoalPoint = self.GoalPoint;
                if (VSize2D(self.OldLocation - self.Pawn.Location) < 1f && self.WantToMove()) self.NavStallTime += Delta;
                else
                {
                    self.NavStallTime = 0f;
                    self.OldLocation = self.Pawn.Location;
                }
                self.DecideMoveTarget();
                if (self.Creature != null && self.Creature.fTimeBeforeStall > 0f) self.fTimeBeforeStall = self.Creature.fTimeBeforeStall;
                if ((self.NavStallTime >= self.fTimeBeforeStall && self.NavStallTime - Delta < self.fTimeBeforeStall) || self.bForceStall) self.Stalled();
                if (!self.IsInState("StateCreatureMoving")) return;
                self.DecideTurnTo();
                if (self.Creature != null && !self.Creature.CanMove()) self.StopMoving();
            }

            public override bool WantToMove(GroundCreatureController self) =>
                (self.MoveTarget != null || !self.movePoint.IsZero()) && self.Creature != null && self.Creature.CanMove();

            /// <summary>DecideGoalTarget: StateMoving's (none), then the creature alters it.</summary>
            public override void DecideGoalTarget(KWAIController self)
            {
                var c = (GroundCreatureController)self;
                if (c.Pawn == null || c.Creature == null) return;
                var gt = c.GoalTarget; var gp = c.GoalPoint;
                c.Creature.AlterGoalTarget(ref gt, ref gp);
                c.GoalTarget = gt; c.GoalPoint = gp;
            }

            /// <summary>DecideMoveTarget: the goal actor (path if unreachable — taken as reachable, see the class note), or
            /// the goal point; the creature alters it; Destination = the move target, the point, or where it stands.</summary>
            public override void DecideMoveTarget(KWAIController self)
            {
                var c = (GroundCreatureController)self;
                c.bForceStall = false;
                if (c.Pawn == null || c.Creature == null) return;
                if (c.GoalTarget != null)
                {
                    c.MoveTarget = c.GoalTarget;   // actorReachable: taken as true
                    if (c.MoveTarget == null) c.FindPathFailed();
                }
                else
                {
                    c.movePoint = c.GoalPoint;   // (0,0,0) or pointReachable: taken as true
                    c.MoveTarget = null;
                }
                var mt = c.MoveTarget; var mp = c.movePoint;
                c.Creature.AlterMoveTarget(ref mt, ref mp);
                c.MoveTarget = mt; c.movePoint = mp;
                if (c.MoveTarget != null) c.Destination = c.MoveTarget.Location;
                else if (!c.movePoint.IsZero()) c.Destination = c.movePoint;
                else c.Destination = c.Pawn.Location;
            }

            /// <summary>DecideTurnTo: face the move target, the move point or straight ahead; the creature alters the focus.</summary>
            public override void DecideTurnTo(GroundCreatureController self)
            {
                if (self.Pawn == null || self.Creature == null) return;
                if (self.MoveTarget != null) self.TurnToActor(self.MoveTarget);
                else if (!self.movePoint.IsZero()) self.TurnToPoint(self.movePoint);
                else self.TurnToRot(self.Pawn.Rotation);
                var f = self.Focus; var fp = self.FocalPoint;
                self.Creature.AlterTurnTo(ref f, ref fp);
                self.Focus = f; self.FocalPoint = fp;
            }

            public override void GoalChanged(GroundCreatureController self) => self.DecideMoveTarget();
            public override void HasNoGoal(GroundCreatureController self) => self.DecideGoalTarget();
            public override void HasNoMove(GroundCreatureController self) => self.DecideMoveTarget();
            public override void MoveTargetReached(KWAIController self) => self.DecideMoveTarget();

            public override void GoalReached(KWAIController self)
            {
                self.DecideGoalTarget();
                if (!self.NavigateStateToGoToWhenDone.IsNone) self.GotoState(self.NavigateStateToGoToWhenDone);
            }

            /// <summary>Stalled: the move is dropped; the creature handles it (HandleStall), else stop and wait.</summary>
            public override void Stalled(GroundCreatureController self)
            {
                self.MoveTarget = null;
                self.MoveTimer = -1f;
                if (self.Creature.HandleStall()) return;
                self.StopMoving();
                self.GotoState(self.GetStateName(), "Wait");
            }

            /// <summary>Tick: Super (StateMoving has none: the global KWAIController.Tick), Global.Tick, MakeDecision.</summary>
            public override void Tick(Actor self, float Delta)
            {
                var c = (GroundCreatureController)self;
                c.Global_Tick(Delta);
                c.Global_Tick(Delta);
                c.MakeDecision(Delta);
            }

            /// <summary>StopMoving: no move; acceleration kept vertical only (all of it for a flyer); the creature's
            /// horizontal velocity stops.</summary>
            public override void StopMoving(KWAIController self)
            {
                var c = (GroundCreatureController)self;
                if (c.Pawn == null || c.Creature == null) return;
                c.MoveTarget = null;
                c.movePoint = Vector.Zero;
                c.Destination = c.Pawn.Location;
                c.MoveTimer = -1f;
                if (c.Creature.CanFly()) c.Pawn.Acceleration = Vector.Zero;
                else c.Pawn.Acceleration = new Vector(0f, 0f, c.Pawn.Acceleration.Z);
                c.Creature.Velocity = new Vector(0f, 0f, c.Creature.Velocity.Z);
            }

            public override string[] Labels => _labels;

            /// <summary>Begin: decide, StartMoving. Move: (no creature: sleep 0.5, Begin) when it can move, decide and
            /// MoveTo the move target's location or the move point (focus kept); else stop; sleep fTimeBetweenNavigations;
            /// again. Wait/stopAction: end.</summary>
            public override int Code(Actor a, int pc)
            {
                var c = (GroundCreatureController)a;
                switch (pc)
                {
                    case 0:   // Begin:
                        {
                            int fv = c.FrameVersion;
                            c.MakeDecision(0f);
                            if (c.FrameVersion != fv) return Stop;
                            c.StartMoving();
                            if (c.FrameVersion != fv) return Stop;
                            goto case 1;
                        }
                    case 1:   // Move:
                        {
                            if (c.Creature == null) { c.Sleep(0.5f); return 0; }
                            int fv = c.FrameVersion;
                            if (c.Creature.CanMove())
                            {
                                if (c.MoveTarget != null)
                                {
                                    c.MakeDecision(0f);
                                    if (c.FrameVersion != fv) return Stop;
                                    if (c.MoveTarget != null) { c.MoveTo(c.MoveTarget.Location, c.Focus); return 4; }
                                }
                                else if (c.movePoint.IsZero())
                                {
                                    c.MakeDecision(0f);
                                    if (c.FrameVersion != fv) return Stop;
                                }
                                else
                                {
                                    c.MakeDecision(0f);
                                    if (c.FrameVersion != fv) return Stop;
                                    c.MoveTo(c.movePoint, c.Focus);
                                    return 4;
                                }
                            }
                            else
                            {
                                c.StopMoving();
                                if (c.FrameVersion != fv) return Stop;
                            }
                            goto case 4;
                        }
                    case 4:
                        c.Sleep(c.fTimeBetweenNavigations);
                        return 1;
                    default:   // Wait: / stopAction:
                        return Stop;
                }
            }
        }

        /// <summary>APawn::ReachedDestination(Goal) (approximation as the scripted moves': within the radii in 2D and the
        /// heights vertically).</summary>
        static bool PawnReached(Pawn P, Actor Goal)
        {
            if (P == null || Goal == null) return true;
            var d = Goal.Location - P.Location;
            float d2 = (float)Math.Sqrt(d.X * d.X + d.Y * d.Y);
            return d2 < P.CollisionRadius + Math.Max(Goal.CollisionRadius, 16f) && Math.Abs(d.Z) < P.CollisionHeight + Math.Max(Goal.CollisionHeight, 16f);
        }

        static float VSize2D(Vector v) => (float)Math.Sqrt(v.X * v.X + v.Y * v.Y);
    }
}

