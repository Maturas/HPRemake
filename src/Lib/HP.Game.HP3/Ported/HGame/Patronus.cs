using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

// FB1126 T33 (agent hp3fb): HGame.PatronumSpell's charge (work/hp3/src/HGame/PatronumSpell.uc) and its charge effects
// (PatBodyChargeEmitter, PatAttractChargeEmitter, PatWandEmitter) — Lupin's Expecto Patronum in 0180 DemExit (the cut
// scene's StartCasting / CastAtTarget, now ported in CutActions.cs) charged nothing before: no charge loop
// (AmbientSound spell_patronus_charge, which the charging spell carries) and no light ring travelling up the arm.
// StateCharge: the spell on the wand's tip; SetupMoveInfo spreads the charge time over the arm's bone segments
// (Body_rShoulder → Body_rElbow → body_rhand → the wand's tip) and spawns the BodyChargeEffect (the ring of light);
// Tick moves it along the current segment (CheckMoveChange), steps the charge levels (CheckChargeChange → SetChargeParams:
// a new PatWandEmitter on the wand tip, the attract effect drawn to the ring) and pitches the wand's sound up with the
// charge. Not drawn (labelled, presentation): PatWandEmitter.SetFactor's and PatAttractChargeEmitter.SetAttractingActor's
// per-instance emitter parameters (the presentation draws the class defaults' emitters).
namespace HP.Game.HP3.HGame
{
    public partial class PatronumSpell
    {
        static readonly baseSpell.StateFlying _baseFlying = new baseSpell.StateFlying();

        /// <summary>PatronumSpell.Tick: Super.Tick (baseSpell).</summary>
        public override void Global_Tick(float DeltaTime) => base.Global_Tick(DeltaTime);

        public virtual float GetChargePercent() => fTotalTime > 0f ? Math.Clamp(fTimeChargingSoFar / fTotalTime, 0f, 1f) : 0f;

        /// <summary>A bone of the caster, else of the wand's mesh (the 'tip').</summary>
        Vector BonePos(Name bone)
        {
            if (spellCaster != null && spellCaster.Ue2GetBoneCoords(bone, out var c)) return c.Origin;
            var wand = SpellWand?.ThirdPersonActor;
            if (wand != null && wand.Ue2GetBoneCoords(bone, out var w)) return w.Origin;
            return spellCaster != null ? spellCaster.Location : Location;   // GetBoneCoords of a missing bone: the actor's origin
        }

        /// <summary>PatronumSpell.SetupMoveInfo: each of the 10 segments' length, the total charge time (the longest
        /// fTimeWhenChargeEnds), each segment's share of it; the body charge effect (first time) facing along the last
        /// segment.</summary>
        public virtual void SetupMoveInfo()
        {
            float fTotalDist = 0f;
            Vector Start = default, End = default;
            for (int i = 0; i < 10; i++)
            {
                Start = BonePos(CMoveInfos[i].StartBone);
                End = BonePos(CMoveInfos[i].EndBone);
                CMoveInfos[i].fDist = (Start - End).Size();
                fTotalDist += CMoveInfos[i].fDist;
                if (CInfos[i].fTimeWhenChargeEnds > fTotalTime) fTotalTime = CInfos[i].fTimeWhenChargeEnds;
            }
            for (int i = 0; i < 10; i++) CMoveInfos[i].fTime = fTotalDist > 0f ? fTotalTime * CMoveInfos[i].fDist / fTotalDist : 0f;
            if (BodyChargeEffect == null)
            {
                BodyChargeEffect = Spawn(CInfos[currentCIndex].BodyChargeFXClass, this) as PatBodyChargeEmitter;
                if (BodyChargeEffect != null)   // Accessed None in the original without the class
                {
                    BodyChargeEffect.Init();
                    BodyChargeEffect.bDeleteOverTime = !bAccumulates;
                    BodyChargeEffect.SetRotation((End - Start).Rotation());
                }
            }
        }

        public virtual void Global_CheckMoveChange(float dtime) { }

        /// <summary>PatronumSpell.Destroyed: Super; SoundPitch back to the default, the ambient (charge) sound off.</summary>
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            SoundPitch = 64;
            AmbientSound = ObjRef.None;
        }

        public new partial class StateCharge
        {
            /// <summary>StateCharge.BeginState: on the wand's tip bone (else based on the owner), the caster and his wand,
            /// PHYS_Trailer (set first, as baseSpell's port: HP.Sim's setPhysics drops a non-walking actor's base), the
            /// charge time from 0, the hero controller, SetupMoveInfo.</summary>
            public override void BeginState(Actor a)
            {
                var self = (PatronumSpell)a;
                self.SetPhysics(EPhysics.PHYS_Trailer);
                if (self.Owner is WeaponWand w) w.AttachActorToWeaponWandBone(self);
                else self.SetBase(self.Owner);
                self.spellCaster = self.Owner?.Owner as Pawn;
                if (self.spellCaster is HPCharacter hc) self.SpellWand = hc.Wand;
                self.fTimeChargingSoFar = 0f;
                self.HPHeroController = self.spellCaster?.Controller as HPHeroController;
                self.SetupMoveInfo();
            }

            /// <summary>StateCharge.EndState: the ring, the attract effects and the charge effect fade out; the charge sound
            /// stops.</summary>
            public override void EndState(Actor a)
            {
                var self = (PatronumSpell)a;
                self.BodyChargeEffect?.FadeOut(0.1f);
                for (int i = 0; i < 10; i++) self.CInfos[i].AttractChargeEffect?.FadeOut(0.05f);
                if (!self.bUseFlyFXForChargeFX && self.fxChargeParticleEffect != null) self.fxChargeParticleEffect.FadeOut(0.1f);
                self.SoundPitch = 64;
                self.AmbientSound = ObjRef.None;
            }

            public override void OnEvent(PatronumSpell self, Name Event) { if (Event == "OnChargeEnd") self.GotoState(Name.None); }

            /// <summary>StateCharge.Tick: Global.Tick; the charge time; charge level and ring position; the cursor's charge
            /// factor; the wand's SoundPitch = 200 × charge.</summary>
            public override void Tick(Actor a, float Delta)
            {
                var self = (PatronumSpell)a;
                self.Global_Tick(Delta);
                if (self.bDeleteMe) return;
                self.fTimeChargingSoFar += Delta;
                self.CheckChargeChange(self.fTimeChargingSoFar);
                if (self.bDeleteMe || !self.IsInState("StateCharge")) return;
                self.CheckMoveChange(Delta);
                self.HPHeroController?.SetSpellChargeFactor(self.GetChargePercent());
                if (self.SpellWand != null) self.SpellWand.SoundPitch = (byte)Math.Clamp((int)(200f * self.GetChargePercent()), 0, 255);
            }

            /// <summary>StateCharge.CheckMoveChange: the ring travels along the current bone segment over its share of the
            /// charge time, turning toward the segment (5 × dt of the difference).</summary>
            public override void CheckMoveChange(PatronumSpell self, float dtime)
            {
                self.fMoveTime += dtime;
                if (self.fMoveTime >= self.currentMoveInfo.fTime)
                {
                    self.currentMoveInfo = self.CMoveInfos[Math.Min(self.currentMIndex++, 9)];
                    self.fMoveTime = 0f;
                }
                float Alpha = self.currentMoveInfo.fTime != 0f ? self.fMoveTime / self.currentMoveInfo.fTime : 1f;
                if (Alpha > 1f) Alpha = 1f;
                var ring = self.BodyChargeEffect;
                if (ring == null) return;   // Accessed None in the original
                ring.lastAlpha = Alpha;
                var Start = self.BonePos(self.currentMoveInfo.StartBone);
                var End = self.BonePos(self.currentMoveInfo.EndBone);
                ring.SetLocation(Start + (End - Start) * Alpha);
                var Rot = ring.Rotation;
                Rot.Pitch &= 65535; Rot.Yaw &= 65535; Rot.Roll &= 65535;
                var d = HP.Game.HP3.kwGame.KWHeroController.RotationDiff((End - Start).Rotation(), Rot);
                float k = 5f * dtime;
                ring.SetRotation(new Rotator(Rot.Pitch + (int)(d.Pitch * k), Rot.Yaw + (int)(d.Yaw * k), Rot.Roll + (int)(d.Roll * k)));
                ring.fTimeToFill = self.currentMoveInfo.fTime;
            }

            /// <summary>StateCharge.CheckChargeChange: entering the next charge level sets its parameters; past the last
            /// level the charge fails (the hero's FailCast).</summary>
            public override void CheckChargeChange(PatronumSpell self, float fTime)
            {
                for (int i = 0; i < 10; i++)
                {
                    if (fTime < self.CInfos[i].fTimeWhenChargeEnds && fTime >= self.currentCInfo.fTimeWhenChargeEnds)
                    {
                        self.SetChargeParams(i);
                        self.fTimeOfLastChargeStart = self.currentCInfo.fTimeWhenChargeEnds;
                        self.fTimeOfNextCharge = self.CInfos[i].fTimeWhenChargeEnds - self.fTimeOfLastChargeStart;
                        self.currentCInfo = self.CInfos[i];
                        self.currentCIndex = i;
                        return;
                    }
                }
                if (fTime > self.currentCInfo.fTimeWhenChargeEnds)
                {
                    self.GotoState(Name.None);
                    (self.spellCaster?.Controller as HPHeroController)?.SetSpellChargeFactor(0f);
                    (self.spellCaster as HPHeroPawn)?.FailCast();
                }
            }

            /// <summary>StateCharge.SetChargeParams: a new charge effect (PatWandEmitter, its factor) on the wand tip; the
            /// attract effect (new, or handed over from the previous level) drawn to the ring; the level's fly effect,
            /// damage and stun.</summary>
            public override void SetChargeParams(PatronumSpell self, int i)
            {
                self.fxChargeParticleEffect?.FadeOut(0f);
                self.fxChargeParticleEffect = self.Spawn(self.CInfos[i].ChargeFXClass, self) as AllSpells;
                (self.fxChargeParticleEffect as PatWandEmitter)?.SetFactor(self.CInfos[i].WandEffectFactor);
                if (self.fxChargeParticleEffect != null) self.SpellWand?.AttachActorToWeaponWandBone(self.fxChargeParticleEffect);
                if (self.currentCInfo.AttractChargeEffect == null)
                    self.CInfos[i].AttractChargeEffect = self.Spawn(self.CInfos[i].AttractChargeFXClass, self.spellCaster) as PatAttractChargeEmitter;
                else
                {
                    self.CInfos[i].AttractChargeEffect = self.currentCInfo.AttractChargeEffect;
                    self.currentCInfo.AttractChargeEffect = null;
                }
                self.CInfos[i].AttractChargeEffect?.SetAttractingActor(self.BodyChargeEffect);
                self.fxFlyParticleEffectClass = self.CInfos[i].FlyFXClass;
                self.Damage = self.CInfos[i].Damage;
                self.fStunFactor = self.CInfos[i].fStunFactor;
            }
        }

        public new partial class StateFlying
        {
            /// <summary>StateFlying.BeginState: Super(baseSpell).BeginState (the flight, the cast sound).</summary>
            public override void BeginState(Actor a) => _baseFlying.BeginState(a);

            /// <summary>StateFlying.EndState: Super; the ambient sound off.</summary>
            public override void EndState(Actor a)
            {
                _baseFlying.EndState(a);
                ((PatronumSpell)a).AmbientSound = ObjRef.None;
            }
        }
    }

    public partial class PatBodyChargeEmitter
    {
        /// <summary>PatBodyChargeEmitter.Init: a KWLookTarget "carrot" owned by the spell becomes this effect's owner
        /// (first time); the original rotation; the time from 0.</summary>
        public virtual void Init()
        {
            if (carrot == null)
            {
                carrot = Spawn(typeof(KWLookTarget), Owner) as KWLookTarget;
                SetOwner(carrot);
            }
            originalRot = Rotation;
            fTimeTillNow = 0f;
        }

        /// <summary>PatBodyChargeEmitter.Tick: empty in the original (it overrides the emitter's tick).</summary>
        public override void Global_Tick(float DeltaTime) { }
    }

    public partial class PatAttractChargeEmitter
    {
        /// <summary>PatAttractChargeEmitter.SetAttractingActor: every emitter's AttractingActor and Opacity 0.3 — per-instance
        /// emitter parameters, not drawn (the presentation draws the class defaults' emitters; labelled).</summary>
        public virtual void SetAttractingActor(Actor A) { }
    }

    public partial class PatWandEmitter
    {
        /// <summary>PatWandEmitter.SetFactor: Emitters[0]'s fade times / lifetime ÷ f and start size × f — per-instance
        /// emitter parameters, not drawn (labelled, as SetAttractingActor).</summary>
        public virtual void SetFactor(float f) { }
    }
}
