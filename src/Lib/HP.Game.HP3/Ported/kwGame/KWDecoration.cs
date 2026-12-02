using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H3.11: kwGame.KWDecoration (work/hp3/src/kwGame/KWDecoration.uc) — the animated props of the Hogwarts Express: the
// swinging cages (Swingcage*/CA*), the shaking luggage (AmbSuitcase3 from the doors' dispatchers), the Lumos cabinet
// (LumosCabinetOpen, 0115), the falling pixie crate (BookBoxFalls), the creature car's chests, snake/spider cages and the
// caged books. Trigger → StateAnimating plays AnimInfos in order (or by chance), with pauses, loops and stops.
// Not ported (labelled): the persistent store (Save/RestorePersistentData), the sound groups played through PlayFX
// (CreationSounds, DestroySounds, ThrownSounds, HitWallEmitterSounds: no Actor.PlayFX in HP.Sim; none set in the Express),
// CMAndLog (debug log).

namespace HP.Game.HP3.kwGame
{
    public partial class KWDecoration
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            CreationTime = Level.TimeSeconds;
        }

        public override void Global_Destroyed() => base.Global_Destroyed();

        /// <summary>singular BaseChange: Super.BaseChange only while colliding.</summary>
        public override void Global_BaseChange()
        {
            if (bCollideActors) base.Global_BaseChange();
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("StateAnimating");

        public virtual void OnEvent(Name E) { }

        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (AnimateOnTouchFromType != null && Other != null && AnimateOnTouchFromType.IsInstanceOfType(Other))
                if (!IsInState("StateAnimating")) GotoState("StateAnimating");
        }

        public override void Global_Landed(Vector HitNormal)
        {
            base.Global_Landed(HitNormal);
            if (EmitterToTurnIntoOnHitWall != null) DoHitWallEmitter();
            if (bDestroyOnLand) Destroy();
        }

        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            base.Global_HitWall(HitNormal, Wall);
            if (EmitterToTurnIntoOnHitWall != null) DoHitWallEmitter();
        }

        public virtual void DoHitWallEmitter()
        {
            Spawn(EmitterToTurnIntoOnHitWall, this, default, Location, Rotation);   // FancySpawn: at the actor
            Destroy();
        }

        public partial class StateAnimating
        {
            public override int GetNextAnim(KWDecoration self)
            {
                if (self.AnimInfos.Count == 0) return 0;
                self.currentAnimIndex %= self.AnimInfos.Count;
                if (self.bPlayRandomly)
                {
                    float randomVal = self.FRand(), sum = 0f;
                    for (int i = 0; i < self.AnimInfos.Count; i++) sum += self.AnimInfos[i].fChanceToPlay;
                    for (int i = 0; i < self.AnimInfos.Count; i++)
                    {
                        if (randomVal <= self.AnimInfos[i].fChanceToPlay / sum) { self.currentAnimIndex = i; return i; }
                        randomVal -= self.AnimInfos[i].fChanceToPlay / sum;
                    }
                }
                return self.currentAnimIndex++;
            }

            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                if (((KWDecoration)a).bTriggerToggles) a.GotoState("StateNotAnimating");
            }

            public override void UnTrigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                if (((KWDecoration)a).bStopAnimatingOnUntrigger) a.GotoState("StateNotAnimating");
            }

            public override void EndState(Actor a) { }

            static readonly string[] _labels = { "Begin", "Select", "Loop", "PlayAnim_lbl" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (KWDecoration)a;
                var infos = self.AnimInfos;
                int i = self.WorkingCurrentAnimIndex;
                switch (pc)
                {
                    case 0:   // Begin
                    case 1:   // Select
                        if (!self.bAnimsStarted) self.bAnimsStarted = true;
                        self.WorkingCurrentAnimIndex = self.GetNextAnim();
                        return 2;
                    case 2:   // Loop
                        if (i >= infos.Count) return Stop;
                        self.Sleep(infos[i].fPauseBeforeAnim);
                        return 20;
                    case 20:
                        if (infos[i].fTweenInTime <= 0f) { var ai = infos[i]; ai.fTweenInTime = 0.1f; infos[i] = ai; }
                        self.PlaySound(infos[i].SoundToPlay, SoundSlot.None, infos[i].SndInfo.Volume, false, infos[i].SndInfo.Radius, infos[i].SndInfo.Pitch);
                        return 3;
                    case 3:   // PlayAnim_lbl
                        if (i >= infos.Count) return Stop;
                        if (infos[i].fTimeForColorFade > 0f)
                        {
                            self.fader = self.Spawn(typeof(FadeActorDelegate)) as FadeActorDelegate;
                            var c = infos[i].ColorToFadeTo;
                            self.fader?.Init(self, c.A, c.R, c.G, c.B, infos[i].fTimeForColorFade, (HP.Game.HP3.Core.Object.enumMoveType)3);
                        }
                        if (self.HasAnim(infos[i].AnimationName))
                        {
                            self.PlayAnim(infos[i].AnimationName, infos[i].fAnimRate <= 0f ? 1f : infos[i].fAnimRate, infos[i].fTweenInTime);
                            self.FinishAnim();
                        }
                        return 30;
                    case 30:
                        self.Sleep(infos[i].fPauseAfterAnim);
                        return 31;
                    case 31:
                        if (infos[i].bStopAtThisAnim)
                        {
                            if (self.bDestroyAfterLastAnim) self.Destroy();
                            else self.GotoState("StateNotAnimating");
                            return Stop;
                        }
                        return infos[i].bLoop ? 2 : 1;
                }
                return Stop;
            }
        }
    }
}
