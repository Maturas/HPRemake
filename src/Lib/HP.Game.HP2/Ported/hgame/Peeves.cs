using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

// H2.12 (hp2quid): hgame.Peeves — the poltergeist placed in the hubs (Type Annoyance: laughs, throws ectoplasm at Harry
// unless a cut scene runs, flies off along his DeathPatrolPoint chain and vanishes; Skurge chases him off) and the
// patrol-point boss variant (MiniBoss: point to point, taunts, ectoplasm volleys, Skurge hits, the defeated trigger).
// Ch2Skurge's boss Peeves is a different class (hgame.BossRailMove, Boss.cs). work/hp2/src/hgame/Peeves.uc.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.Peeves.</summary>
    public partial class Peeves
    {
        static readonly string[] _begin = { "Begin" };
        const int Stop = StateNode.Stop;
        const int Annoyance = 0;

        bool IsAnnoyance => (int)Type == Annoyance;

        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            bFlipPushable = true;
            lockSpell = true;
            vHome = Location;
            SetCollision(true, false, false);
        }

        /// <summary>hgame.Peeves.PostBeginPlay: an annoyance heads for the nearest 'DeathPatrolPoint' (speed 190); a mini
        /// boss starts at the nearest patrol point and finds its boss trigger; the ghost trail.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (IsAnnoyance)
            {
                DeathPatrolPoint = "DeathPatrolPoint";
                AirSpeed = 190.0f;
                FindClosestDeathPoint();
            }
            else
            {
                GotoFirstPoint();
                foreach (var t in AllActors<BossEncounterTrigger>("BossPeevesTrigger")) { peevesTrigger = t; break; }
            }
            ParticleFXActor = this.SpawnUnowned(typeof(HPParticle.GhostTrail), default, Location) as Engine.ParticleFX;
            if (ParticleFXActor != null) ParticleFXActor.Lifetime.Base = fParticleTrailLife;
        }

        /// <summary>hgame.Peeves.HandleSpellSkurge: an annoyance is chased off; the boss is hit.</summary>
        public override bool HandleSpellSkurge(baseSpell spell, Vector vHitLocation)
        {
            GotoState(IsAnnoyance ? "DontAnnoyHarry" : "stateHitBySpell");
            return true;
        }

        public override float GetHealth() => Health / 100;   // integer division, as written

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            ParticleFXActor?.SetLocation(Location + new Vector(0f, 0f, -15.0f));
        }

        void SayVoice(string id)
        {
            sSoundID = id;
            peevesVoice = QuidDialog.Load(this, sSoundID);
            PlaySound(peevesVoice, SoundSlot.Talk);
        }

        public virtual void PeevesOuch()
        {
            switch (Rand(3))
            {
                case 0: sSoundID = "peeves_ow01"; break;
                case 1: sSoundID = "peeves_ow02"; break;
                case 2: sSoundID = "peeves_ow03"; break;
            }
            SayVoice(sSoundID);
        }

        public virtual void PeevesYell() => SayVoice("peeves_ow_long");

        public virtual void PeevesLaughing()
        {
            switch (Rand(3))
            {
                case 0: sSoundID = "PC_PVS_happy01fx"; break;
                case 1: sSoundID = "PC_PVS_happy02fx"; break;
                case 2: sSoundID = "PC_PVS_happy03fx"; break;
            }
            SayVoice(sSoundID);
        }

        public virtual void PeevesTaunting()
        {
            sSoundID = Rand(2) == 0 ? "PC_PVS_Chal2Skurge_23" : "PC_PVS_Chal2Skurge_24";
            SayVoice(sSoundID);
        }

        public virtual void StopPeevesDialog() => StopSound(peevesVoice, SoundSlot.Talk);

        /// <summary>hgame.Peeves.Trigger: the boss starts (BossPeevesTrigger, to his point).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (IsAnnoyance) return;
            TriggerEvent("BossPeevesTrigger", this, null);
            GotoState("MoveToPoint");
        }

        public virtual void GotoFirstPoint()
        {
            PatrolPoint ClosestPoint = null;
            float fClosestDist = 1000000.0f;
            foreach (var p in AllActors<PatrolPoint>())
            {
                float fDist = VSize(Location - p.Location);
                if (fDist < fClosestDist)
                {
                    fClosestDist = fDist;
                    ClosestPoint = p;
                }
            }
            CurrentPoint = ClosestPoint;
        }

        public virtual void GotoNextPoint() => CurrentPoint = CurrentPoint?.NextPatrolPoint;

        public virtual void FindClosestDeathPoint()
        {
            PatrolPoint ClosestPoint = null;
            float fClosestDist = 1000000.0f;
            foreach (var p in AllActors<PatrolPoint>(DeathPatrolPoint))
            {
                float fDist = VSize(Location - p.Location);
                if (fDist < fClosestDist)
                {
                    fClosestDist = fDist;
                    ClosestPoint = p;
                }
            }
            CurrentPoint = ClosestPoint;
        }

        /// <summary>hgame.Peeves.PlayerCutCapture: an annoyance goes away; the boss idles.</summary>
        public override void PlayerCutCapture() => GotoState(IsAnnoyance ? "GoAway" : "CutIdle");

        public override void PlayerCutRelease()
        {
            if (IsAnnoyance) return;
            GotoState(bGameOver ? "stateDestroyPeeves" : "stateWaitForTrigger");
        }

        public override Vector GetCamTargetLoc() => Location;
        public override Vector GetTargetLocation() => Location;
        public override Vector GetHarryFaceLocation() => LocationOf(peevesTrigger);
        public override Vector GetHarryMovementCenter() => LocationOf(peevesTrigger);

        void FaceHarry()
        {
            vTargetDir = Normal(LocationOf(Victim) - Location);   // Not the original (co-op, O2 round 3): Victim, Coop.cs
            DesiredRotation = ToRotator(vTargetDir);
        }

        void Halt()
        {
            Acceleration = Vector.Zero;
            Velocity = Vector.Zero;
        }

        void ThrowSound()
        {
            throwSound = Rand(2) == 0 ? new ObjRef("HPSounds.Critters_sfx.peeves_throw") : new ObjRef("HPSounds.Critters_sfx.peeves_throw2");
            PlaySound(throwSound, SoundSlot.None, RandRange(0.6f, 1.0f), false, 95000.0f, RandRange(0.8f, 1.2f));
        }

        /// <summary>state stateIdle (auto): an annoyance annoys Harry; the boss idles waiting for its trigger.</summary>
        public new partial class stateIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                if (self.IsAnnoyance) self.GotoState("stateAnnoyHarry");
                else
                {
                    self.LoopAnim("Idle");
                    self.GotoState("stateWaitForTrigger");
                }
                return Stop;
            }
        }

        public partial class CutIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                self.LoopAnim("Idle");
                self.Halt();
                return Stop;
            }
        }

        /// <summary>state MoveToPoint: flies straight at the current point facing Harry; there, torments him.</summary>
        public partial class MoveToPoint
        {
            public override string[] Labels => _begin;
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Peeves)a;
                self.Global_Tick(DeltaTime);
                self.MoveSmooth(self.vDir * self.AirSpeed * DeltaTime);
                if (VSize2D(self.Location - LocationOf(self.CurrentPoint)) < 10f) self.GotoState("stateTormentHarry");
                self.FaceHarry();
            }
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                self.vDir = Normal(LocationOf(self.CurrentPoint) - self.Location);
                self.LoopAnim("Flying");
                return Stop;
            }
        }

        /// <summary>state stateTormentHarry: idle facing Harry; a taunt (1/3) or a laugh with a taunt animation; then the
        /// volley.</summary>
        public partial class stateTormentHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(0.7f);
                        return 1;
                    case 1:
                        self.LoopAnim("Idle");
                        self.FaceHarry();
                        self.Halt();
                        if (self.Rand(3) == 0)
                        {
                            self.PeevesTaunting();
                            self.PlayAnim("Taunt");
                            goto case 2;
                        }
                        self.PeevesLaughing();
                        self.PlayAnim(self.Rand(2) == 0 ? "taunt_2" : "taunt_3");
                        self.Sleep(1.0f);
                        return 2;
                    case 2:
                        self.sleepTime = self.GetSoundDuration(self.peevesVoice);
                        self.Sleep(self.sleepTime - 2.0f);
                        return 3;
                    case 3:
                        self.LoopAnim("Flying");
                        self.GotoState("stateHitHarryLots");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateHitHarryLots: 2–3 ectoplasm throws at Harry, then the next point.</summary>
        public partial class stateHitHarryLots
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.randSpells = self.Rand(2) + 1;
                        self.spellCount = 0;
                        goto case 1;
                    case 1:
                        if (self.spellCount > self.randSpells) goto case 3;
                        self.FaceHarry();
                        self.PlayAnim("throw", 1.2f);
                        self.Sleep(0.68f);
                        return 2;
                    case 2:
                        self.ThrowSound();
                        self.SpawnSpell(typeof(spellEcto), self.Victim);   // Not the original (co-op, O2 round 3): Victim, Coop.cs
                        self.Sleep(0.3f);
                        self.spellCount++;
                        return 1;
                    case 3:
                        self.LoopAnim("Flying");
                        self.GotoNextPoint();
                        self.GotoState("MoveToPoint");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateWaitForTrigger
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                self.LoopAnim("Idle");
                self.Halt();
                return Stop;
            }
        }

        public partial class stateRunAway
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { ((Peeves)a).Halt(); return Stop; }
        }

        public partial class stateGoHome
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { ((Peeves)a).Halt(); return Stop; }
        }

        /// <summary>state stateHitBySpell: HitDamage off; the ouch and the pre-fly animation; at 0 health the yell, the
        /// defeated trigger and the end of the encounter; else on to the next point.</summary>
        public partial class stateHitBySpell
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.Health = Int(self.Health - self.HitDamage);
                        if (self.Health <= 0) self.eVulnerableToSpell = ESpellType.SPELL_None;
                        self.Halt();
                        self.StopPeevesDialog();
                        self.PeevesOuch();
                        self.PlayAnim("prefly");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        if (self.Health <= 0)
                        {
                            self.bGameOver = true;
                            self.PeevesYell();
                            self.SendDefeatedTrigger();
                            self.PlayerHarry?.StopBossEncounter();
                        }
                        else
                        {
                            self.GotoNextPoint();
                            self.GotoState("MoveToPoint");
                        }
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateAnnoyHarry: a laugh, flying still, facing Harry; unless a cut scene runs 1–2 ectoplasm
        /// throws; then away.</summary>
        public partial class stateAnnoyHarry
        {
            public override string[] Labels => _begin;
            public override void BeginState(Actor a) => a.LoopAnim("Flying");
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("taunt_2");
                        self.PeevesLaughing();
                        self.Sleep(1.0f);
                        return 1;
                    case 1:
                        self.SetPhysics(EPhysics.PHYS_Flying);
                        self.Halt();
                        self.Sleep(0.5f);
                        return 2;
                    case 2:
                        self.FaceHarry();
                        self.randSpells = self.Rand(1) + 1;
                        self.spellCount = 0;
                        if (self.PlayerHarry?.myHUD is baseHUD hud && hud.bCutSceneMode) goto case 5;
                        goto case 3;
                    case 3:
                        if (self.spellCount > self.randSpells) goto case 5;
                        self.FaceHarry();
                        self.PlayAnim("throw", 1.2f);
                        self.Sleep(0.68f);
                        return 4;
                    case 4:
                        self.ThrowSound();
                        self.SpawnSpell(typeof(spellEcto), self.Victim);   // Not the original (co-op, O2 round 3): Victim, Coop.cs
                        self.Sleep(0.3f);
                        self.spellCount++;
                        return 3;
                    case 5:
                        self.GotoState("GoAway");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state DontAnnoyHarry: the pre-fly animation, an ouch, away.</summary>
        public partial class DontAnnoyHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("prefly");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.PeevesOuch();
                        self.GotoState("GoAway");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state GoAway: flies to the current point; at the chain's end he vanishes, else a laugh and on.</summary>
        public partial class GoAway
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Flying");
                        self.MoveTo(LocationOf(self.CurrentPoint));
                        return 1;
                    case 1:
                        if (self.CurrentPoint == null || self.CurrentPoint.NextPatrolPoint == null)
                        {
                            self.GotoState("stateDestroyPeeves");
                            return Stop;
                        }
                        self.CurrentPoint = self.CurrentPoint.NextPatrolPoint;
                        self.Halt();
                        self.FaceHarry();
                        self.PeevesLaughing();
                        self.PlayAnim("taunt_3");
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.GotoState("GoAway");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateDestroyPeeves: the trail fades, gone 0.2 s later.</summary>
        public partial class stateDestroyPeeves
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.ParticleFXActor?.Shutdown();
                        self.Sleep(0.2f);
                        return 1;
                    case 1:
                        self.Destroy();
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
