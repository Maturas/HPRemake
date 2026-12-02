using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;
using static HP.Sim.StateNode;

// Owner feedback L54 (2026-11-14, fourth round: "elf/imp enemies stand and do nothing"): hgame.Imp was a scaffold stub
// (every function and state unported, so the imps stayed in their first pose). Hand port of hgame.Imp: an imp waits
// (or waits for a trigger), patrols, runs at Harry when he comes within SightRadius (2D), bites him (fDamageAmount),
// runs back home, takes a breather after BreathingTimeInterval of chasing, gives up when led farther than SightRadius
// from home; Flipendo knocks it back (numAttacks hits → stunned, pick-up-able for timeStunned), Harry carries it (it
// struggles timeWarningWhileCarried before the end, then bites itself free) and throws it (stateBeingThrown →
// ThrownLanded: stunned again on the ground, or stateDied when a Despawner — the imp home's hole — took it).
// Source: work/hp2/src/hgame/Imp.uc. The debug messages (cm / ClientMessage, BOOL_DEBUG_AI) are dropped.

namespace HP.Game.HP2.hgame
{
    public partial class Imp
    {
        static Imp _defaults;
        /// <summary>The class default object (Default.CollisionRadius / CollisionHeight / DrawScale).</summary>
        static Imp Defaults { get { lock (typeof(Imp)) return _defaults ??= new Imp(); } }

        /// <summary>hgame.Imp.KilledBy.</summary>
        public override void Global_KilledBy(Pawn EventInstigator) => GotoState("stateDied");

        /// <summary>hgame.Imp.PreBeginPlay: home here, Flipendo-pushable, spell lock, the idle loop.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            vHome = Location;
            bFlipPushable = true;
            lockSpell = true;
            LoopAnim(new Name("Idle"));
        }

        /// <summary>hgame.Imp.PostBeginPlay: home here; the bite distance is Harry's radius + its own + 5.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            vHome = Location;
            attackDistance = PlayerHarry.CollisionRadius + CollisionRadius + 5;
        }

        /// <summary>
        /// hgame.Imp.SetDifficulty: a random run speed (GroundRunSpeed − 10 + FRand·35), then per difficulty the attacks,
        /// stun time, run speed, chase time and carry warning (case 2 falls through into case 3, as written); stun ≥ 7 s,
        /// warning ≥ 2 s. Level.Game.Difficulty: HP.Sim has no GameInfo — the player's Difficulty (as FireCrab/Boss).
        /// </summary>
        public virtual void SetDifficulty()
        {
            randomRunningSpeed = GroundRunSpeed - 10 + FRand() * 35;
            switch (PlayerHarry != null ? PlayerHarry.Difficulty : 1)
            {
                case 0:
                    timeStunnedDefault += 2;
                    randomRunningSpeed -= 5;
                    BreathingTimeInterval -= 2;
                    timeWarningWhileCarried += 2;
                    break;
                case 1:
                    break;
                case 2:
                    numAttacksDefault += 2;
                    timeStunnedDefault -= 5;
                    BreathingTimeInterval += 2;
                    randomRunningSpeed += 5;
                    timeWarningWhileCarried -= 2;
                    goto case 3;
                case 3:
                    numAttacksDefault += 2;
                    timeStunnedDefault -= 7;
                    BreathingTimeInterval += 3;
                    randomRunningSpeed += 10;
                    timeWarningWhileCarried -= 3;
                    break;
            }
            if (timeStunnedDefault < 7) timeStunnedDefault = 7.0f;
            if (timeWarningWhileCarried < 2) timeWarningWhileCarried = 2.0f;
            numAttacks = numAttacksDefault;
            timeStunned = timeStunnedDefault;
            runningForHarry = BreathingTimeInterval;
        }

        /// <summary>hgame.Imp.PlayerCutCapture: remember the state, CutIdle.</summary>
        public override void PlayerCutCapture()
        {
            SavedState = GetStateName();
            GotoState("CutIdle");
        }

        /// <summary>hgame.Imp.PlayerCutRelease.</summary>
        public override void PlayerCutRelease() => GotoState(SavedState);

        void PlayCritter(string name, float radius) =>
            PlaySound(new ObjRef("HPSounds.Critters_sfx." + name), SoundSlot.None, RandRange(0.6f, 1.0f), Radius: radius, Pitch: RandRange(0.8f, 1.2f));

        /// <summary>hgame.Imp.playHitSound: one of imp_ouch_01..05.</summary>
        public virtual void playHitSound() => PlayCritter("imp_ouch_0" + (Rand(5) + 1), 95000f);

        /// <summary>hgame.Imp.playDieSound: imp_die_01 / 04 / 05.</summary>
        public virtual void playDieSound()
        {
            int r = Rand(3);
            PlayCritter(r == 0 ? "imp_die_01" : r == 1 ? "imp_die_04" : "imp_die_05", 95000f);
        }

        /// <summary>hgame.Imp.playAttackSound: one of imp_attack_01..05.</summary>
        public virtual void playAttackSound() => PlayCritter("imp_attack_0" + (Rand(5) + 1), 95000f);

        /// <summary>hgame.Imp.playThrownSound: imp_scream.</summary>
        public virtual void playThrownSound()
        {
            impThrownSound = new ObjRef("HPSounds.Critters_sfx.imp_scream");
            PlaySound(impThrownSound, SoundSlot.None, RandRange(0.6f, 1.0f), Radius: 95000f, Pitch: RandRange(0.8f, 1.2f));
        }

        /// <summary>hgame.Imp.playBiteSound: imp_bite_01 / 02 (radius 10000).</summary>
        public virtual void playBiteSound() => PlayCritter("imp_bite_0" + (Rand(2) + 1), 10000f);

        /// <summary>hgame.Imp.HandleSpellFlipendo: HChar's push, then stateHitByFlipendo.</summary>
        public override bool Global_HandleSpellFlipendo(baseSpell spell, Vector vHitLocation)
        {
            base.Global_HandleSpellFlipendo(spell, vHitLocation);
            GotoState("stateHitByFlipendo");
            return true;
        }

        /// <summary>hgame.Imp.Landed: HChar's landing, the struggle sound off; got away from Harry when it was escaping or
        /// carried.</summary>
        public override void Global_Landed(Vector HitNormal)
        {
            base.Global_Landed(HitNormal);
            StopSound(impStruggleSound, SoundSlot.Misc);
            if (IsInState("stateGetAwayFromHarry") || IsInState("stateBeingCarried")) GotoState("stateGotAwayFromHarry");
        }

        /// <summary>hgame.Imp.ThrownLanded: the collision from the draw scale (height ≥ 13), sounds off; stunned on the
        /// ground, or stateDied when despawned.</summary>
        public override void ThrownLanded(Vector HitNormal)
        {
            var def = Defaults;
            float newR = def.CollisionRadius * DrawScale / def.DrawScale;
            float NewH = def.CollisionHeight * DrawScale / def.DrawScale;
            if (NewH < 13) NewH = 13.0f;
            SetCollisionSize(newR, NewH);
            StopSound(impStruggleSound, SoundSlot.Misc);
            StopSound(impThrownSound, SoundSlot.None);
            if (!bDespawned) GotoState("HitGroundWhenThrown");
            else if (GetStateName() != "stateDied") GotoState("stateDied");
        }

        /// <summary>hgame.Imp.GoAfterHarry: Harry within SightRadius (2D).</summary>
        public virtual bool GoAfterHarry() => VSize2D(PlayerHarry.Location - Location) < SightRadius;

        /// <summary>hgame.Imp.ReadyPosition: Harry within the bite distance (2D).</summary>
        public virtual bool ReadyPosition() => VSize2D(PlayerHarry.Location - Location) < attackDistance;

        /// <summary>hgame.Imp.Trigger: start (RandomWait).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("RandomWait");

        /// <summary>
        /// hgame.Imp.Tick: the stun timer (carried: the struggle warning, then bite free; else up again), patrol → chase
        /// when Harry is near, picked up → carried, the chase's breath timer, too far from home → HarryGotAway, close →
        /// bite.
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (bStunned)
            {
                timeStunned -= DeltaTime;
                if (bCarried)
                {
                    if (timeStunned <= timeWarningWhileCarried && !bPlayedWarning)
                    {
                        bPlayedWarning = true;
                        impStruggleSound = new ObjRef("HPSounds.Critters_sfx.imp_attack_01");
                        PlaySound(impStruggleSound, SoundSlot.Misc, RandRange(0.6f, 1.0f), Radius: 95000f, Pitch: RandRange(0.8f, 1.2f));   // [Loop] (audio)
                        LoopAnim(new Name("struggle"));
                    }
                    if (timeStunned <= 0) GotoState("stateGetAwayFromHarry");
                }
                else if (timeStunned <= 0) GotoState("stateUpFromStunned");
            }
            if (IsInState("patrol") && GoAfterHarry())
            {
                vHome = Location;
                GotoState("stateMoveTowardHarry");
            }
            if (bObjectCanBePickedUp && Owner == PlayerHarry && GetStateName() != "stateBeingCarried" && !IsInState("stateGetAwayFromHarry"))
                GotoState("stateBeingCarried");
            if (IsInState("stateMoveTowardHarry"))
            {
                runningForHarry -= DeltaTime;
                if (runningForHarry <= 0) GotoState("takeABreather");
            }
            if ((IsInState("stateMoveTowardHarry") || IsInState("stateBiteHarry")) && VSize(Location - vHome) > SightRadius) GotoState("HarryGotAway");
            if (IsInState("stateMoveTowardHarry") && ReadyPosition()) GotoState("stateBiteHarry");
        }

        static void StopMoving(Imp self)
        {
            self.Acceleration = Vector.Zero;
            self.Velocity = Vector.Zero;
        }

        /// <summary>state CutIdle: stopped, idle; a trigger during the scene starts it afterwards (RandomWait).</summary>
        public partial class CutIdle
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => ((Imp)a).SavedState = new Name("RandomWait");

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                StopMoving(self);
                self.LoopAnim(new Name("Idle"));
                return StateNode.Stop;
            }
        }

        /// <summary>state stateIdle (auto): 0.2 s, the difficulty, walk; wait for a trigger, or RandomWait.</summary>
        public new partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(0.2f);
                        return 1;
                    case 1:
                        self.SetDifficulty();
                        self.GroundSpeed = self.GroundWalkSpeed;
                        self.LoopAnim(new Name("Walk"));
                        if (self.bWaitForTrigger) self.GotoState("stateWaitForTrigger");
                        else
                        {
                            self.GroundSpeed = self.GroundWalkSpeed;
                            self.LoopAnim(new Name("Walk"));
                            self.GotoState("RandomWait");
                        }
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }

        /// <summary>state RandomWait: 0.5–1.5 s, then patrol.</summary>
        public partial class RandomWait
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                if (pc == 0) { self.Sleep(self.FRand() + 0.5f); return 1; }
                self.GotoState("patrol");
                return StateNode.Stop;
            }
        }

        /// <summary>state stateMoveTowardHarry: the breath timer reset; stop, fidget 1 s, the attack cry, run at Harry
        /// (randomRunningSpeed, run ×1.5) in 0.2 s steps, level.</summary>
        public partial class stateMoveTowardHarry
        {
            public override void BeginState(Actor a) { var self = (Imp)a; self.runningForHarry = self.BreathingTimeInterval; }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.LoopAnim(new Name("fidget_1"));
                        self.Sleep(1.0f);
                        return 2;
                    case 2:
                        self.playAttackSound();
                        self.GroundSpeed = self.randomRunningSpeed;
                        self.LoopAnim(new Name("run"), 1.5f);
                        goto case 1;
                    case 1: // Loop:
                        self.MoveToward(self.PlayerHarry);
                        return 3;
                    case 3:
                        self.currentRotation = self.Rotation;
                        self.currentRotation.Pitch = 0;
                        self.SetRotation(self.currentRotation);
                        self.Sleep(0.2f);
                        return 1;
                }
                return StateNode.Stop;
            }
        }

        /// <summary>state takeABreather: level, idle once, stop, fidget 2.5–3.5 s, chase again.</summary>
        public partial class takeABreather
        {
            public override void BeginState(Actor a) { var self = (Imp)a; self.runningForHarry = self.BreathingTimeInterval; }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                switch (pc)
                {
                    case 0:
                        self.currentRotation = self.Rotation;
                        self.currentRotation.Pitch = 0;
                        self.DesiredRotation = self.currentRotation;
                        self.SetRotation(self.currentRotation);
                        self.PlayAnim(new Name("Idle"));
                        self.FinishAnim();
                        return 1;
                    case 1:
                        StopMoving(self);
                        self.LoopAnim(new Name("fidget_1"));
                        self.Sleep(self.FRand() + 2.5f);
                        return 2;
                    case 2:
                        self.GotoState("stateMoveTowardHarry");
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }

        /// <summary>state stateBiteHarry: stop, turn to Harry; close enough → bite (anim ×2, 0.4 s, the bite sound, the
        /// damage if still close), else a fidget; 0.2 s; run away.</summary>
        public partial class stateBiteHarry
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                var h = self.PlayerHarry;
                switch (pc)
                {
                    case 0:
                        StopMoving(self);
                        self.vTargetDir = h.Location;
                        self.vTargetDir.Z = self.Location.Z;
                        self.TurnTo(self.vTargetDir);
                        return 1;
                    case 1:
                        if (VSize(h.Location - self.Location) < self.attackDistance + 12)
                        {
                            self.PlayAnim(new Name("Attack"), 2.0f);
                            self.Sleep(0.4f);
                            return 2;
                        }
                        self.PlayAnim(new Name("fidget_1"));
                        self.FinishAnim();
                        return 3;
                    case 2:
                        self.playBiteSound();
                        if (VSize(h.Location - self.Location) < self.attackDistance + 12)
                            h.TakeDamage((int)self.fDamageAmount, self.Owner as Pawn, self.Location, self.Velocity * 1, new Name("Imp"));
                        goto case 3;
                    case 3:
                        self.Sleep(0.2f);
                        return 4;
                    case 4:
                        self.GotoState("stateRunAway");
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }

        /// <summary>state stateRunAway: run (×1.5) home in MoveTo + 0.1 s steps until within 18 uu, or Harry is ready to
        /// be bitten again near home; then walk, RandomWait.</summary>
        public partial class stateRunAway
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim(new Name("run"), 1.5f);
                        self.flag = false;
                        goto case 1;
                    case 1:
                        if (VSize2D(self.Location - self.vHome) > 18 && !self.flag)
                        {
                            self.MoveTo(self.vHome);
                            return 2;
                        }
                        self.GroundSpeed = self.GroundWalkSpeed;
                        self.LoopAnim(new Name("Walk"));
                        self.GotoState("RandomWait");
                        return StateNode.Stop;
                    case 2:
                        self.Sleep(0.1f);
                        return 3;
                    case 3:
                        if (VSize(self.Location - self.vHome) < self.SightRadius && self.ReadyPosition()) self.flag = true;
                        goto case 1;
                }
                return StateNode.Stop;
            }
        }

        /// <summary>state HarryGotAway: stop, step back, face Harry, fidget, an ouch, 1.5 s, run away.</summary>
        public partial class HarryGotAway
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                if (pc == 0)
                {
                    StopMoving(self);
                    self.SetLocation(self.OldLocation);
                    self.vTemp = new Vector(self.PlayerHarry.Location.X, self.PlayerHarry.Location.Y, self.Location.Z);
                    self.vTargetDir = Normal(self.vTemp - self.Location);
                    self.DesiredRotation = self.vTargetDir.Rotation();
                    self.LoopAnim(new Name("fidget_1"));
                    self.playHitSound();
                    self.Sleep(1.5f);
                    return 1;
                }
                self.GotoState("stateRunAway");
                return StateNode.Stop;
            }
        }

        /// <summary>state stateBeingThrown: small collision; the scream, 'thrown', then 'thrownLoop' (3 s); landing →
        /// ThrownLanded (HPawn.stateBeingThrown's Landed; its Touch/Bump/HitWall only print).</summary>
        public new partial class stateBeingThrown
        {
            public override void BeginState(Actor a) => a.SetCollisionSize(5.0f, 13.0f);
            public override void Landed(Actor a, Vector HitNormal) => ((Imp)a).ThrownLanded(HitNormal);
            public override void Touch(Actor a, Actor Other) { }
            public override void Bump(Actor a, Actor Other) { }
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) { }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                switch (pc)
                {
                    case 0:
                        self.StopSound(self.impStruggleSound, SoundSlot.Misc);
                        self.playThrownSound();
                        self.PlayAnim(new Name("thrown"));
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.LoopAnim(new Name("thrownLoop"));
                        self.Sleep(3.0f);
                        return 2;
                }
                return StateNode.Stop;
            }
        }

        /// <summary>state stateHitByFlipendo: an ouch; the last allowed hit stuns it (pick-up-able, the die cry, knocked
        /// back, stays down: Tick counts the stun); else knocked back, stunned, up again, run away.</summary>
        public partial class stateHitByFlipendo
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                switch (pc)
                {
                    case 0:
                        self.playHitSound();
                        if (--self.numAttacks <= 0)
                        {
                            self.numAttacks = self.numAttacksDefault;
                            self.bStunned = true;
                            self.bObjectCanBePickedUp = true;
                            self.timeStunned = self.timeStunnedDefault;
                            self.playDieSound();
                            self.PlayAnim(new Name("KnockBack"));
                            self.FinishAnim();
                            return StateNode.Stop;
                        }
                        self.PlayAnim(new Name("KnockBack"));
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.LoopAnim(new Name("Stunned"));
                        self.Sleep(0.1f);
                        return 2;
                    case 2:
                        self.PlayAnim(new Name("wakingup2run"));
                        self.FinishAnim();
                        return 3;
                    case 3:
                        self.GotoState("stateRunAway");
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }

        /// <summary>state stateUpFromStunned: no longer pick-up-able, the attacks back, wake up, run away.</summary>
        public partial class stateUpFromStunned
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                if (pc == 0)
                {
                    self.bObjectCanBePickedUp = false;
                    self.bStunned = false;
                    self.numAttacks = self.numAttacksDefault;
                    self.PlayAnim(new Name("wakingup2run"));
                    self.FinishAnim();
                    return 1;
                }
                self.GotoState("stateRunAway");
                return StateNode.Stop;
            }
        }

        /// <summary>state HitGround: the stunned loop.</summary>
        public partial class HitGround
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.LoopAnim(new Name("Stunned")); return StateNode.Stop; }
        }

        /// <summary>state HitGroundWhenThrown: stunned again (full time, pick-up-able), an ouch, the stunned loop.</summary>
        public partial class HitGroundWhenThrown
        {
            public override void BeginState(Actor a)
            {
                var self = (Imp)a;
                self.timeStunned = self.timeStunnedDefault;
                self.bStunned = true;
                self.bObjectCanBePickedUp = true;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                self.playHitSound();
                self.LoopAnim(new Name("Stunned"));
                return StateNode.Stop;
            }
        }

        /// <summary>state stateBeingCarried: carried (the Tick's struggle timer); on leaving it, free again.</summary>
        public partial class stateBeingCarried
        {
            public override void BeginState(Actor a) => ((Imp)a).bCarried = true;

            public override void EndState(Actor a)
            {
                var self = (Imp)a;
                self.bCarried = false;
                self.bStunned = false;
                self.bPlayedWarning = false;
                self.bObjectCanBePickedUp = false;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.LoopAnim(new Name("Carried")); return StateNode.Stop; }
        }

        /// <summary>state stateGetAwayFromHarry: bites the carrier free (anim ×2, 0.4 s, damage).</summary>
        public partial class stateGetAwayFromHarry
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                if (pc == 0)
                {
                    self.PlayAnim(new Name("Attack"), 2.0f);
                    self.Sleep(0.4f);
                    return 1;
                }
                self.PlayerHarry.TakeDamage((int)self.fDamageAmount, self.Owner as Pawn, self.Location, self.Velocity * 1, new Name("Imp"));
                return StateNode.Stop;
            }
        }

        /// <summary>state stateGotAwayFromHarry: fidget facing Harry 1.5 s, run away.</summary>
        public partial class stateGotAwayFromHarry
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                if (pc == 0)
                {
                    self.LoopAnim(new Name("fidget_1"));
                    self.vTemp = new Vector(self.PlayerHarry.Location.X, self.PlayerHarry.Location.Y, self.Location.Z);
                    self.vTargetDir = Normal(self.vTemp - self.Location);
                    self.DesiredRotation = self.vTargetDir.Rotation();
                    self.Sleep(1.5f);
                    return 1;
                }
                self.GotoState("stateRunAway");
                return StateNode.Stop;
            }
        }

        /// <summary>state stateWaitForTrigger: idle, a fidget every 10 s, until triggered (Trigger → RandomWait).</summary>
        public partial class stateWaitForTrigger
        {
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Imp)a;
                self.Global_Tick(DeltaTime);
                self.timeIdleFidgit -= DeltaTime;
                if (self.timeIdleFidgit <= 0) self.bFidgit = true;
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim(new Name("Idle"));
                        goto case 1;
                    case 1: // Loop:
                        if (self.bFidgit)
                        {
                            self.bFidgit = false;
                            self.PlayAnim(new Name("fidget_1"));
                            self.FinishAnim();
                            return 2;
                        }
                        goto case 3;
                    case 2:
                        self.timeIdleFidgit = 10.0f;
                        self.LoopAnim(new Name("Idle"));
                        goto case 3;
                    case 3:
                        self.Sleep(0.5f);
                        return 1;
                }
                return StateNode.Stop;
            }
        }

        /// <summary>state stateDied: the scream off, the pop, dust (tiny or small), gone.</summary>
        public partial class stateDied
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Imp)a;
                self.StopSound(self.impThrownSound, SoundSlot.None);
                self.PlaySound(new ObjRef("HPSounds.General.horklump_mushroom_head_explode"), SoundSlot.None, self.RandRange(0.6f, 1.0f), Radius: 70000f, Pitch: self.RandRange(0.8f, 1.2f));
                if (self.Rand(2) == 0) self.Spawn(typeof(HPParticle.DustCloud01_tiny), self, default, self.Location, self.Rotation);
                else self.Spawn(typeof(HPParticle.DustCloud02_small), self, default, self.Location, self.Rotation);
                self.Destroy();
                return StateNode.Stop;
            }
        }
    }
}
