using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H3.4 (hp3dev4): kwGame.KWGenericSpawner (work/hp3/src/kwGame/KWGenericSpawner.uc) — chests, pumpkins, crates, armoires,
// topiaries …: hit by their spell (Alohomora for HGame.Hpgenericspawner) they open, spawn goodies (beans, cards) with a
// toss, close again while they have lives, and end. The Hogwarts Express's chest (0080, ChestSpawner) and pumpkin.
// Not ported (labelled): bone positions (GetBoneCoords: StartBone / Emitts.StartBone use StartPos instead — no HP3 spawner
// of the Express sets a bone), the persistent lives (HP3 saves: SavePersistentData) and the end fade
// (FadeActorDelegate: a bDestroable spawner with a fade time is destroyed at once). Sounds: FB1126 T27, GenericSpawnerSounds.cs.
namespace HP.Game.HP3.kwGame
{
    public partial class KWGenericSpawner
    {
        /// <summary>KWGenericSpawner.PostBeginPlay: vulnerability saved once; how many goodie classes; exact numbers when
        /// any GoodiesNumber is set; no goodies → not vulnerable; the emitter position.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (!bInitialized)
            {
                vulnerableToClassSaved = vulnerableToClass;
                bInitialized = true;
            }
            int i;
            for (i = 0; i < 8; i++) if (GoodieToSpawn[i] == null) break;
            HowManyObjectsToSpawn = i;
            if (Lives <= 0) HowManyObjectsToSpawn = 0;
            bSpawnExactNumbers = false;
            for (i = 0; i < 8; i++) if (GoodiesNumber[i] != 0) bSpawnExactNumbers = true;
            if (HowManyObjectsToSpawn <= 0) vulnerableToClass = null;
            FindEmitterPos();
        }

        public virtual void FindBaseParticlePos()
        {
            var Dir = StartPos;
            Dir.Z += BaseParticlesZOffset;
            Dir = Rot(Dir, Rotation);
            BaseParticlePos = Dir + Location;
        }

        public virtual void FindEmitterPos() => BaseEmitterPos = Rot(Emitts.StartPos, Rotation) + Location;

        /// <summary>KWGenericSpawner.SpawnObject: a goodie (Index, or a random class) at StartPos (rotated), random yaw,
        /// tossed: without StartVel within ±0.5 rad of the facing, 1–2 out and 1–2 up × StartVelMultiplier; else
        /// StartVel ± StartVelVariance; falling; a spawn flash.</summary>
        public virtual void SpawnObject(int Index)
        {
            if (HowManyObjectsToSpawn <= 0) return;
            Vector Vel;
            if (StartVel.X == 0f && StartVel.Y == 0f && StartVel.Z == 0f)
            {
                var N = Rotation.Vector();
                N.Z = 0f;
                float nLength = N.Size();
                float sinAngle, cosAngle;
                if (nLength == 0f)
                {
                    float Angle = RandRange(0f, 6.2832f);
                    sinAngle = (float)Math.Sin(Angle); cosAngle = (float)Math.Cos(Angle);
                }
                else
                {
                    float sinAlpha = N.Y / nLength, cosAlpha = N.X / nLength;
                    float betha = RandRange(-0.5f, 0.5f);
                    float sinBetha = (float)Math.Sin(betha), cosBetha = (float)Math.Cos(betha);
                    sinAngle = sinBetha * cosAlpha + cosBetha * sinAlpha;
                    cosAngle = cosBetha * cosAlpha - sinBetha * sinAlpha;
                }
                float Length = RandRange(1f, 2f);
                Vel = new Vector(Length * cosAngle, Length * sinAngle, 1f + FRand()) * StartVelMultiplier;
            }
            else
            {
                Vel = new Vector(StartVel.X + RandRange(-StartVelVariance.X, StartVelVariance.X),
                                 StartVel.Y + RandRange(-StartVelVariance.Y, StartVelVariance.Y),
                                 StartVel.Z + RandRange(-StartVelVariance.Z, StartVelVariance.Z));
            }
            var Dir = Rot(StartPos, Rotation) + Location;
            var R = new Rotator(0, Rand(65535), 0);
            var cls = Index < 0 ? GoodieToSpawn[Rand(HowManyObjectsToSpawn)] : GoodieToSpawn[Index];
            var newspawn = cls != null ? FancySpawn(cls, null, default, Dir, R) : null;
            if (newspawn == null) return;   // Accessed None in the original
            newspawn.Velocity = Vel;
            newspawn.SetPhysics(EPhysics.PHYS_Falling);
            // bNoIgnoreEncroachers → newspawn.bIgnoreEncroachers = false: HP.Sim has no bIgnoreEncroachers (default false).
            var flash = SingleParticle[Rand(3)];
            if (flash != null) Spawn(flash, null, default, Dir);
            PlaySingleSound();   // FB1126 T27: PlaySound(SingleSound[Rand(3)], …) (GenericSpawnerSounds.cs)
        }

        public virtual void SavePersistentData() { }      // HP3 saves: not ported
        public virtual void RestorePersistentData() { }

        public partial class stateStart
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                if (((KWGenericSpawner)a).bActivateOnTrigger) a.GotoState("stateHitBySpell");
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var s = (KWGenericSpawner)a;
                if (s.bActivateOnTrigger) { s.vulnerableToClassSaved = null; s.vulnerableToClass = null; }
                if (s.Lives <= 0) { s.GotoState("stateEnd"); return Stop; }
                if (!s.Anims.Start.IsNone && s.HasAnim(s.Anims.Start)) s.LoopAnim(s.Anims.Start, s.Anims.StartAnimRate);
                if (s.Emitts.Start != null) s.StartEmitter = s.Spawn(s.Emitts.Start, null, default, s.BaseEmitterPos) as HP.Game.HP3.Engine.Emitter;
                return Stop;
            }
        }

        public partial class stateEnd
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var s = (KWGenericSpawner)a;
                s.vulnerableToClass = null;
                if (s.bDestroable) { s.Destroy(); return Stop; }   // with fTimeToFadeAtEnd the original fades first (not ported)
                if (!s.Anims.End.IsNone && s.HasAnim(s.Anims.End)) s.PlayAnim(s.Anims.End, s.Anims.EndAnimRate);
                if (s.Emitts.End != null) s.Spawn(s.Emitts.End, null, default, s.BaseEmitterPos);
                return Stop;
            }
        }

        public partial class stateHitBySpell
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var s = (KWGenericSpawner)a;
                switch (pc)
                {
                    case 0:
                        s.vulnerableToClass = null;
                        if (s.Lives > 0) s.Lives--;
                        s.AnimRate = 0f;   // StopAnimating (native): the animation stops
                        if (s.StartEmitter != null) { s.StartEmitter.Kill(); s.StartEmitter = null; }
                        if (!s.Anims.Opening.IsNone) s.PlayOpeningSound();   // FB1126 T27 (GenericSpawnerSounds.cs)
                        if (s.Emitts.Opening != null) s.Spawn(s.Emitts.Opening, null, default, s.BaseEmitterPos);
                        if (!s.Anims.Opening.IsNone && s.HasAnim(s.Anims.Opening))
                        {
                            s.PlayAnim(s.Anims.Opening, s.Anims.OpeningAnimRate);
                            s.FinishAnim();
                            return 1;
                        }
                        s.Sleep(s.BaseDelay * s.RandRange(0.8f, 1.2f));
                        return 1;
                    case 1:
                        s.PlaySpawningSound();   // FB1126 T27
                        if (!s.SpawningAnim.IsNone && s.HasAnim(s.SpawningAnim)) s.LoopAnim(s.SpawningAnim, s.SpawningAnimRate);
                        if (s.Emitts.Spawning != null) s.SpawningEmitter = s.Spawn(s.Emitts.Spawning, null, default, s.BaseEmitterPos) as HP.Game.HP3.Engine.Emitter;
                        if (s.BaseParticles != null) { s.FindBaseParticlePos(); s.Spawn(s.BaseParticles, null, default, s.BaseParticlePos); }
                        s.RandomNums = s.Limits.Min >= s.Limits.Max ? s.Limits.Min : (int)s.RandRange(s.Limits.Min, s.Limits.Max);
                        s.CurrentNum = 0;
                        s.CurrentNum1 = 0;
                        goto case 2;
                    case 2:
                        // the spawn loops: one goodie after each GoodieDelay·(0.8..1.2)
                        if (!s.bSpawnExactNumbers)
                        {
                            if (s.CurrentNum < s.RandomNums) { s.Sleep(s.GoodieDelay * s.RandRange(0.8f, 1.2f)); return 3; }
                        }
                        else
                        {
                            while (s.CurrentNum < 8 && s.CurrentNum1 >= s.GoodiesNumber[s.CurrentNum]) { s.CurrentNum++; s.CurrentNum1 = 0; }
                            if (s.CurrentNum < 8) { s.Sleep(s.GoodieDelay * s.RandRange(0.8f, 1.2f)); return 3; }
                        }
                        goto case 4;
                    case 3:
                        if (!s.bSpawnExactNumbers) { s.SpawnObject(-1); s.CurrentNum++; }
                        else { s.SpawnObject(s.CurrentNum); s.CurrentNum1++; }
                        goto case 2;
                    case 4:
                        if (!s.SpawningAnim.IsNone && s.HasAnim(s.SpawningAnim)) { s.FinishAnim(); return 5; }
                        goto case 5;
                    case 5:
                        if (s.SpawningEmitter != null) { s.SpawningEmitter.Kill(); s.SpawningEmitter = null; }
                        if (s.Lives >= 0 && !s.HitBySpellEvent.IsNone) s.TriggerEvent(s.HitBySpellEvent, s, null);
                        if (s.Lives > 0)
                        {
                            if (!s.Anims.Closing.IsNone && s.HasAnim(s.Anims.Closing))
                            {
                                s.PlayClosingSound();   // FB1126 T27
                                if (s.Emitts.Closing != null) s.Spawn(s.Emitts.Closing, null, default, s.BaseEmitterPos);
                                s.PlayAnim(s.Anims.Closing, s.Anims.ClosingAnimRate);
                                s.FinishAnim();
                                return 6;
                            }
                            goto case 6;
                        }
                        s.vulnerableToClass = null;
                        if (!s.NoMoreLivesEvent.IsNone) s.TriggerEvent(s.NoMoreLivesEvent, s, null);
                        s.PlayEndSound();   // FB1126 T27
                        s.GotoState("stateEnd");
                        return Stop;
                    case 6:
                        s.vulnerableToClass = s.vulnerableToClassSaved;
                        s.GotoState("stateStart");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
