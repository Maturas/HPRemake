using System;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;
using MoveType = HP.Game.HP3.Core.Object.enumMoveType;

// H3.3 part 5: the two fights of HP3_Adv1Express — the flying books (0120 pixie intro … 0127 PixieExit: a PoxieManager
// with FlyingBook creatures) and the Monster Book of Monsters (0150 Draco … 0157 MBOMVictory: MonsterBook, its pages,
// MBookCombatManager). Hand ports of kwGame.CombatManager/CompanionCombatManager, HGame.PoxieManager, HGame.Poxie,
// HGame.FlyingBook, HGame.MonsterBook, HGame.MonsterBookPage, HGame.MonsterBookPageController, HGame.MBookCombatManager
// and kwGame.KWPawn.TrailingCharFightWithHero (work/hp3/src/...).
// The companions join the fights through their combat controllers (H3.3 part 6: CompanionCombat.cs).
// Not the original (labelled, reduced): a flying book that went active hovers where it flew out to (Poxie statePause/stateMove/stateAttack:
// its flights and rock throws are not ported); a page attacks with the air attack only (the original's "if (true)"
// branch); battle comments (MakeAKidTalk) and the HUD's boss health item are presentation (the flying books' sounds: H3.CHK).
// FB1126 T31: the Monster Book's and its pages' sounds, the pages' trail/explosion emitters and spawn animations ported.

namespace HP.Game.HP3.kwGame
{
    public partial class CombatManager
    {
        public virtual bool IsActive() => false;
        public virtual void StartFight(KWPawn inLeadChar, KWPawn aBossFocus) { }
        public virtual void StopFight(bool bHerosWereSuccessful) { }
    }

    public partial class CompanionCombatManager
    {
        /// <summary>CompanionCombatManager.StartFight: lead char; the enemy box around the boss (or itself) and every
        /// enemy of the type/tag; boss focus; StateActive.</summary>
        public override void StartFight(KWPawn inLeadChar, KWPawn aBossFocus)
        {
            LeadChar = inLeadChar;
            Level.PlayerHeroActor?.OnEvent("CompanionCombat_OnStartedFight");
            bStoppedFightStanceAnimsThisGame = false;
            vBoxLLB = vBoxURT = aBossFocus != null ? aBossFocus.Location : Location;
            FightWithHero_BossTag = aBossFocus != null ? aBossFocus.Tag : TagOfCreatures;
            vBoxLLB.X += EnemyLoc_DestPositionRange.X.Min; vBoxURT.X += EnemyLoc_DestPositionRange.X.Max;
            vBoxLLB.Y += EnemyLoc_DestPositionRange.Y.Min; vBoxURT.Y += EnemyLoc_DestPositionRange.Y.Max;
            vBoxLLB.Z += EnemyLoc_DestPositionRange.Z.Min; vBoxURT.Z += EnemyLoc_DestPositionRange.Z.Max;
            if (DefaultEnemyClassType != null)
                foreach (var A in AllActors<Actor>(FightWithHero_BossTag).Where(a => DefaultEnemyClassType.IsInstanceOfType(a)))
                {
                    NumInitialEnemies++;
                    vBoxLLB = new Vector(Math.Min(vBoxLLB.X, A.Location.X), Math.Min(vBoxLLB.Y, A.Location.Y), Math.Min(vBoxLLB.Z, A.Location.Z));
                    vBoxURT = new Vector(Math.Max(vBoxURT.X, A.Location.X), Math.Max(vBoxURT.Y, A.Location.Y), Math.Max(vBoxURT.Z, A.Location.Z));
                    StartFight_FoundInitialEnemy(A);
                }
            aFightWithHero_BossFocus = aBossFocus;
            vFightWithHero_BossFocus = aBossFocus != null ? aBossFocus.Location : Location;
            clsFightWithHero_BossType = aBossFocus != null ? aBossFocus.GetType() : DefaultEnemyClassType;
            if (LeadChar != null) LeadChar.aBoss = aBossFocus;
            GotoState("StateActive");
            fTimeSinceLastKillByLeadChar = Level.TimeSeconds + 1f;
        }

        public virtual void StartFight_FoundInitialEnemy(Actor A) { }

        public override void StopFight(bool bHerosWereSuccessful)
        {
            aFightWithHero_BossFocus = null;
            Level.PlayerHeroActor?.OnEvent("CompanionCombat_OnStoppedFight");
            GotoState("StateInactive");
        }

        public virtual Type GetShootTargetType() => clsFightWithHero_BossType;
        public virtual Name GetShootTargetTag() => FightWithHero_BossTag;

        public virtual void EnemyKilled(Pawn Killer)
        {
            if (Killer is HGame.harry) { fTimeSinceLastKillByLeadChar = Level.TimeSeconds; (Killer as KWPawn)?.OnEvent("LCKilledACompanionCombatCreature"); }
            if (!EventToSendWhenEnemyKilled.IsNone) TriggerEvent(EventToSendWhenEnemyKilled, this, Killer);
        }

        /// <summary>CompanionCombatManager.BossDefeated: stop (won), the companions back to trailing, EventToSendWhenDone.</summary>
        public virtual void BossDefeated()
        {
            StopFight(true);
            if (Level.PlayerHeroActor is KWPawn h)
                for (int i = 0; i < 2; i++) h.TrailingChar[i]?.KWAIController?.GotoState("stateTrailLeadChar");
            TriggerEvent(EventToSendWhenDone, this, null);
        }

        /// <summary>CompanionCombatManager.GetCompanionCombatControllerType: DefaultEnemyClassType's (CompanionCombat.cs).</summary>
        public virtual Type GetCompanionCombatControllerType() => CompanionCombatControllerTypeOf(DefaultEnemyClassType);
        public virtual bool IsManagerFor(KWPawn P) => P == aFightWithHero_BossFocus;
        public virtual bool ShouldPlayHelpComment() => Level.TimeSeconds - fTimeSinceLastKillByLeadChar > 4f;

        public partial class StateInactive
        {
            public override void BeginState(Actor self) { }
            public override void EndState(Actor self) { }
            public override void Tick(Actor self, float DeltaTime) { }
            public override void Timer(Actor self) { }
        }

        public partial class StateActive
        {
            public override void Tick(Actor a, float dt)
            {
                var self = (CompanionCombatManager)a;
                self.Global_Tick(dt);
                if (!self.bStoppedFightStanceAnimsThisGame && self.AutoStopFightStanceAnimsDistance > 0f && self.Level.PlayerHeroActor != null
                    && VSize(self.Level.PlayerHeroActor.Location - self.Location) > self.AutoStopFightStanceAnimsDistance)
                {
                    (self.Level.PlayerHeroActor as KWPawn)?.OnEvent("SwitchToNormalStanceAnims_AndCompanions");
                    self.bStoppedFightStanceAnimsThisGame = true;
                }
            }
        }
    }

    public partial class KWPawn
    {
        /// <summary>
        /// kwGame.KWPawn.TrailingCharFightWithHero("TrailingCharFightWithHero &lt;label&gt; &lt;boss label&gt;
        /// &lt;controller&gt;"): only for the lead char and one of its trailing chars; the boss by label (or the manager
        /// tagged EnemyManagerTag); its CompanionCombatManager (found or spawned from DefaultManagerClass). The companion's
        /// combat controller is not ported (it keeps trailing); HPCompanionCombatController.StartFightingWithLeadChar's
        /// manager start for a MonsterBook boss is kept: ccm.StartFight(lead char, boss).
        /// </summary>
        public virtual void TrailingCharFightWithHero(string Command, Name EnemyManagerTag = default)
        {
            string inCutName = KWHelper.ParseDelimitedString(Command, " ", 2, false);
            if (Controller is KWCutController || string.IsNullOrEmpty(inCutName) || !IsLeadChar()) return;
            int iTC;
            if (TrailingChar[0] != null && string.Equals(TrailingChar[0].Label, inCutName, StringComparison.OrdinalIgnoreCase)) iTC = 0;
            else if (TrailingChar[1] != null && string.Equals(TrailingChar[1].Label, inCutName, StringComparison.OrdinalIgnoreCase)) iTC = 1;
            else return;
            string S = KWHelper.ParseDelimitedString(Command, " ", 3, false);
            KWPawn aBossFocus = null;
            if (S != "") foreach (var p in AllActors<KWPawn>()) if (string.Equals(p.Label, S, StringComparison.OrdinalIgnoreCase)) { aBossFocus = p; break; }
            CompanionCombatManager enemyManager = null;
            if (aBossFocus == null)
            {
                if (EnemyManagerTag.IsNone) return;
                enemyManager = AllActors<CompanionCombatManager>(EnemyManagerTag).FirstOrDefault();
                if (enemyManager == null) return;
            }
            else
            {
                enemyManager = AllActors<CompanionCombatManager>().FirstOrDefault(m => m.IsManagerFor(aBossFocus));
                if (enemyManager == null && aBossFocus.DefaultManagerClass != null) enemyManager = Spawn(aBossFocus.DefaultManagerClass) as CompanionCombatManager;
                if (enemyManager == null) return;
            }
            // H3.3 part 6 (CompanionCombat.cs): the manager's companion combat controller class, or the command's 4th word
            // (DynamicLoadObject of 'HGame.SomeControllerType'); the trailing char gets it (CreateKWAIController).
            var clsController = enemyManager.GetCompanionCombatControllerType();
            string clsName = KWHelper.ParseDelimitedString(Command, " ", 4, false);
            if (clsName != "")
            {
                int dot = clsName.LastIndexOf('.');
                var t = Hp3Classes.CreateResolver().Find(dot >= 0 ? clsName.Substring(dot + 1) : clsName);
                if (t != null && typeof(KWAIController).IsAssignableFrom(t)) clsController = t;
            }
            CutLog.Add(XLevel, $"{ObjectName} is creating CompanionController:{clsController?.Name} for {inCutName} (manager {enemyManager.ObjectName}, boss {aBossFocus?.ObjectName})");
            if (TrailingChar[iTC]?.KWAIController == null) return;
            if (clsController != null) TrailingChar[iTC].CreateKWAIController(clsController);
            TrailingChar[iTC].KWAIController?.StartFightingWithLeadChar(aBossFocus, enemyManager);
        }
    }

    public partial class KWAIController
    {
        /// <summary>KWAIController.StartFightingWithLeadChar: a non-trailing companion rejoins the lead char; the lead
        /// char hears OnTrailingCharJoinsFight (empty in KWPawn); both switch to the fight offsets.</summary>
        public virtual void StartFightingWithLeadChar(KWPawn aBossFocus, CompanionCombatManager enemyManager = null)
        {
            if (!IsTrailingChar())
                foreach (var H in AllActors<KWPawn>()) if (H.IsLeadChar()) { H.AddTrailingChar(KWPawn); break; }
            if (LeadChar == null) return;
            LeadChar.SetVarsForCompanionFighting();
            KWPawn?.SetVarsForCompanionFighting();
        }
    }

    public partial class KWPawn
    {
        public virtual void SetVarsForCompanionFighting() { DegreeOffsetFromBehind = DegreeOffsetFromBehindFight; DistanceOffset = DistanceOffsetFight; OnEvent("SwitchToFightStanceAnims"); }
        public virtual void SetVarsForCompanionNormal() { DegreeOffsetFromBehind = DegreeOffsetFromBehindOriginal; DistanceOffset = DistanceOffsetOriginal; OnEvent("SwitchToNormalStanceAnims"); }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class Creatures
    {
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            if (!EventToSendWhenDestroyed.IsNone && Level.TimeSeconds != CreationTime)
                TriggerEvent(EventToSendWhenDestroyed, this, this);
        }
    }

    public partial class PoxieManager
    {
        /// <summary>PoxieManager.StartFight: once; the creatures tagged TagOfCreatures: the first NumCreaturesThisWave
        /// (WaveData[0] or all found) are triggered (fly out), the rest destroyed; missing ones spawned.</summary>
        public override void StartFight(KWPawn inLeadChar, KWPawn aBossFocus)
        {
            if (bActivated) return;
            bActivated = true;
            if (TagOfCreatures.IsNone) return;
            var first = AllActors<KWPawn>(TagOfCreatures).FirstOrDefault();
            base.StartFight(Level.PlayerHeroActor as HPHeroPawn, first);
            NumCreaturesThisWave = NumInitialEnemies;
            if (WaveData.Count > 0 && WaveData[0].NumCreatures > 0) NumCreaturesThisWave = WaveData[0].NumCreatures;
            WaveCounter = 0;
            int i = 0;
            foreach (var A in AllActors<KWPawn>(TagOfCreatures).ToList())
            {
                if (i < NumCreaturesThisWave)
                {
                    A.Trigger(this, null);
                    if (A is Poxie p) p.fRockThrowChance = ThrowObjectPercentChance / 100f;
                }
                else
                {
                    if (A is Creatures c) c.EventToSendWhenDestroyed = Name.None;
                    A.Destroy();
                }
                i++;
            }
            for (; i < NumCreaturesThisWave; i++) CreateEnemy();
        }

        public override void StopFight(bool bHerosWereSuccessful) { base.StopFight(bHerosWereSuccessful); bActivated = false; }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => StartFight(Level.PlayerHeroActor as HPHeroPawn, null);

        /// <summary>PoxieManager.CreateEnemy: a DefaultEnemyClassType FancySpawned (no owner) in the enemy box, hidden, flying
        /// out of the manager. hp3content18: was a plain Spawn owned by the manager — a pixie whose random point was blocked
        /// was never made, so its wave could not be finished (HP3_GroundsHub's pixie battle 2: two of the second wave);
        /// FancySpawn tries the point moved up to 70 UU along each axis first, as the original.</summary>
        public virtual KWPawn CreateEnemy()
        {
            var at = new Vector(RandRange(vBoxLLB.X, vBoxURT.X), RandRange(vBoxLLB.Y, vBoxURT.Y), RandRange(vBoxLLB.Z, vBoxURT.Z));
            var A = FancySpawn(DefaultEnemyClassType, null, TagOfCreatures, at, (Level.PlayerHeroActor.Location - Location).Rotation()) as Poxie;
            if (A == null) { CutLog.Add(XLevel, $"{ObjectName} error: could not spawn a poxie... probably this manager is in geometry"); return null; }
            A.FlyOutOfObjectOnTriggerTag = Tag;
            A.bHidden = true;
            A.Trigger(this, null);
            A.fRockThrowChance = ThrowObjectPercentChance / 100f;
            return A;
        }

        /// <summary>PoxieManager.EnemyKilled: count the wave down; next wave or BossDefeated (→ EventToSendWhenDone).</summary>
        public override void EnemyKilled(Pawn Killer)
        {
            if (!bActivated) return;
            if (Killer is harry) { fTimeSinceLastKillByLeadChar = Level.TimeSeconds; (Killer as KWPawn)?.OnEvent("LCKilledACompanionCombatCreature"); }
            NumCreaturesThisWave--;
            if (NumCreaturesThisWave <= 0)
            {
                do WaveCounter++; while (WaveCounter < WaveData.Count && WaveData[WaveCounter].NumCreatures <= 0);
                if (WaveCounter >= WaveData.Count) BossDefeated();
                else
                {
                    NumCreaturesThisWave = WaveData[WaveCounter].NumCreatures;
                    for (int i = 0; i < NumCreaturesThisWave; i++) CreateEnemy();
                    LeadChar?.TrailingCharOnEvent("ResetForNextWave");
                }
            }
            if (!EventToSendWhenEnemyKilled.IsNone) TriggerEvent(EventToSendWhenEnemyKilled, this, Killer);
        }
    }

    public partial class Poxie
    {
        /// <summary>hp3content12 (H3.21): poxies send KWPawn.DestroyedEvent — HP3_Adv6Paddock's four pixies count their
        /// defeat on Counter1 (poxiecounter → poxieherswitchdis: 9060Adv6Rabit) through it. Part of the labelled opt-in
        /// scope of KWPawn.Destroyed (Bundimun.cs).</summary>
        public override bool Ue2SendsDestroyedEvent => true;

        /// <summary>Poxie.PostBeginPlay: start location, vulnerability saved and off until active, AI controller,
        /// hidden → no collision, move points.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            vStartLoc = Location;
            VulnerableToClassSave = vulnerableToClass;
            vulnerableToClass = null;
            CreateKWAIController();
            if (bHidden) SetCollision(false, false, false);
            MovePointsArray.Clear();
            if (!TagOfMovePoints.IsNone) foreach (var A in AllActors<Actor>(TagOfMovePoints)) MovePointsArray.Add(A);
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            bActive = !bActive;
            if (manager == null && Other is PoxieManager pm) manager = pm;
            OnEvent(bActive ? "GoActive" : "GoInactive");
        }

        public override void Global_OnEvent(Name E)
        {
            base.Global_OnEvent(E);
            if (E == "GoActive") GotoState(!FlyOutOfObjectOnTriggerTag.IsNone ? "stateFlyOutOfObject" : "stateGoActive");
            else if (E == "GoInactive") GotoState("StateIdle");
        }

        /// <summary>Poxie.OnHandleSpell_Rictusempra: knocked away (300 along the spell, 150 up, falling at half gravity);
        /// the first time: the hero controller and the manager count the kill, stateFallingToDeath.</summary>
        public override bool Global_OnHandleSpell_Rictusempra(baseSpell spell, Vector vHitLocation)
        {
            var V = spell != null ? spell.Velocity : Hp3Game.VRand(this) * new Vector(1f, 1f, 0f);
            V = Normal(V) * 300f;
            V.Z += 150f;
            Velocity = V;
            float g = PhysicsVolume != null ? PhysicsVolume.Gravity.Z : -800f;
            ConstantAcceleration = new Vector(0f, 0f, -0.5f * g);
            DestroyDelegates();
            SetPhysics(EPhysics.PHYS_Falling);
            if (!IsInState("stateFallingToDeath"))
            {
                Pawn inst = spell != null ? spell.spellCaster : Level.PlayerHeroActor;
                manager?.EnemyKilled(inst);
                GotoState("stateFallingToDeath");
            }
            SetCollisionSize(CollisionRadius, 1f);
            return true;
        }

        public static new Type GetCompanionCombatControllerType() => typeof(PoxieCompanionController);

        /// <summary>Poxie.SpawnABean: a clsGoodieTypeToSpawn tossed toward the hero.</summary>
        public virtual void SpawnABean()
        {
            if (clsGoodieTypeToSpawn == null) return;
            var A = Spawn(clsGoodieTypeToSpawn, this, default, Location);
            if (A == null) return;
            var V = Normal(Level.PlayerHeroActor.Location - Location) * 3f + Hp3Game.VRand(this);
            V.Z += 3f;
            A.Velocity = V * 55f;
            A.SetPhysics(EPhysics.PHYS_Falling);
            // H3.CHK: the bean's pop (was not ported).
            var fx = new FxRandom(this, 11);
            PlaySound(Snd("Magic.spawn_bean0" + (fx.Rand(3) + 1)), SoundSlot.None, null, false, null, fx.RandRange(0.7f, 1.3f));
        }

        static ObjRef Snd(string s) => new ObjRef("SoundEffects." + s);

        // H3.CHK: Poxie's sounds (Poxie.uc; were empty — "presentation", so the pixies, the Express and library flying books
        // and Peeves' inherited ones never made a sound), with the script's Rand / RandRange choices drawn from FxRandom
        // (labelled: the gameplay random sequence is left as it was).
        /// <summary>Poxie.PlayStartupSound: ambience_spookycreature08 (SLOT_None, volume 0.1 quiet / 1), pitch 0.7–1.3.</summary>
        public virtual void PlayStartupSound(bool bPlayQuiet = false)
            => PlaySound(Snd("Creatures.ambience_spookycreature08"), SoundSlot.None, bPlayQuiet ? 0.1f : 1f, false, null, new FxRandom(this, 12).RandRange(0.7f, 1.3f));
        /// <summary>Poxie.PlayAttackSound: PIX_attack_01–05 (SLOT_Misc, pitch 0.7–1.3), then sparkleball_launch01–03 (SLOT_None,
        /// volume 10, pitch 0.8–1.2).</summary>
        public virtual void PlayAttackSound()
        {
            var fx = new FxRandom(this, 13);
            var s = Snd("Creatures.PIX_attack_0" + (fx.Rand(5) + 1));
            PlaySound(s, SoundSlot.Misc, null, false, null, fx.RandRange(0.7f, 1.3f));
            s = Snd("Magic.sparkleball_launch0" + (fx.Rand(3) + 1));
            PlaySound(s, SoundSlot.None, 10f, false, null, fx.RandRange(0.8f, 1.2f));
        }
        /// <summary>Poxie.PlayTalkSound: PIX_talk_01–06 (SLOT_Misc, pitch 0.7–1.3).</summary>
        public virtual void PlayTalkSound() { var fx = new FxRandom(this, 14); var s = Snd("Creatures.PIX_talk_0" + (fx.Rand(6) + 1)); PlaySound(s, SoundSlot.Misc, null, false, null, fx.RandRange(0.7f, 1.3f)); }
        /// <summary>Poxie.PlayOuchSound: pixie_ouch1–6 (SLOT_Misc, pitch 0.7–1.3).</summary>
        public virtual void PlayOuchSound() { var fx = new FxRandom(this, 15); var s = Snd("Creatures.pixie_ouch" + (fx.Rand(6) + 1)); PlaySound(s, SoundSlot.Misc, null, false, null, fx.RandRange(0.7f, 1.3f)); }
        public virtual void PlayMoveSound() { }
        /// <summary>Poxie.StopMoveSound: PlaySound(silence, SLOT_Misc) (KWPawn.silence; None on a pixie).</summary>
        public virtual void StopMoveSound() => PlaySound(silence, SoundSlot.Misc);
        public virtual void StartAmbientSound() { }
        public virtual void Global_ThrowRock() { }

        public partial class StateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { var s = (Poxie)a; s.LoopAnim(s.IdleAnimName, s.RandRange(0.8f, 1.2f), 0.5f); return Stop; }
        }

        public partial class stateFlyOutOfObject
        {
            /// <summary>stateFlyOutOfObject.BeginState: no collision; jump to the object it flies out of.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Poxie)a;
                self.SetCollision(false, false, false);
                var A = self.AllActors<Actor>(self.FlyOutOfObjectOnTriggerTag).FirstOrDefault();
                if (A == null) return;
                Hp3Game.FancySetLocation(self, A.Location);
            }
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => ((Poxie)a).bWaitToAttack = false;

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            /// <summary>Begin: optional delay, shown (collision on when it was visible), fly back to its start location
            /// (ease-to, FlyOutOfObjectTime) and then stateGoActive2.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Poxie)a;
                switch (pc)
                {
                    case 0:
                        if (self.bDoInitialDelayBeforeShowing) { self.Sleep(self.RandRange(self.DelayBeforeShowingLow, self.DelayBeforeShowingHigh)); return 1; }
                        goto case 1;
                    case 1:
                        if (!self.bHidden) self.SetCollision(true, self.bBlockActors, self.bBlockPlayers);
                        self.bHidden = false;
                        self.LoopAnim(self.IdleAnimName, self.RandRange(0.8f, 1.2f), 0.5f);
                        self.PlayStartupSound();   // H3.CHK
                        self.DoFlyTo(self.vStartLoc, MoveType.MOVE_TYPE_EASE_TO, self.RandRange(self.FlyOutOfObjectTimeMin, self.FlyOutOfObjectTimeMax), "stateGoActive2", new Vector(1f, 1f, 4f));
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateGoActive
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Poxie)a;
                if (pc == 0) { self.Sleep(self.RandRange(0.25f, 1f)); return 1; }
                self.PlayStartupSound();   // H3.CHK
                self.GotoState("stateGoActive2");
                return Stop;
            }
        }

        public partial class stateGoActive2
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            /// <summary>stateGoActive2: collision, PHYS_Rotating, vulnerable again; then wait to attack (or move).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Poxie)a;
                if (pc == 0)
                {
                    self.StartAmbientSound();   // H3.CHK (the flying books' flapping loop)
                    self.SetCollision(true, true, true);
                    self.SetPhysics(EPhysics.PHYS_Rotating);
                    self.vulnerableToClass = self.VulnerableToClassSave;
                    self.Sleep(self.RandRange(0.25f, 1f));
                    return 1;
                }
                self.GotoState(self.bWaitToAttack ? "stateWaitToAttack" : "stateMove");
                return Stop;
            }
        }

        public partial class stateWaitToAttack
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => a.GotoState("stateWaitToAttack", "Delay");
            static readonly string[] _labels = { "Begin", "Delay" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Poxie)a;
                switch (pc)
                {
                    case 0: self.Sleep(10f); return 0;
                    case 1: self.Sleep(self.RandRange(0f, 1.25f)); return 2;
                    case 2: self.GotoState("stateMove"); return Stop;   // stateMove: not ported (hovers)
                }
                return Stop;
            }
        }

        public partial class stateFallingToDeath
        {
            /// <summary>stateFallingToDeath.BeginState: gone in 2.5–3.5 s with its trail; the ambient loop stops (H3.CHK).</summary>
            public override void BeginState(Actor a)
            {
                var self = (Poxie)a;
                self.LifeSpan = self.RandRange(2.5f, 3.5f);
                if (self.PoxieTrailEmitter != null) self.PoxieTrailEmitter.LifeSpan = self.LifeSpan;
                self.AmbientSound = ObjRef.None;
            }
            /// <summary>stateFallingToDeath.Landed: the ouch and the burst (H3.CHK: were not ported), then Landed.</summary>
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (Poxie)a;
                self.PlayOuchSound();
                if (self.PoxieBurstEmitterClass != null) self.Spawn(self.PoxieBurstEmitterClass);
                a.GotoState("stateFallingToDeath", "Landed");
            }
            public override bool IsDead(Poxie self) => true;
            static readonly string[] _labels = { "Begin", "Landed" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.PlayAnim("FallHit", 1f, 0.1f); a.FinishAnim(); return 100;
                    case 100: a.LoopAnim("Fall", 1f, 0.1f); a.Sleep(1000f); return Stop;
                    case 1: a.PlayAnim("FallLand", 1f, 0.1f); a.FinishAnim(); return 101;
                    case 101: a.LoopAnim("FallSit", 1f, 0.1f); return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class FlyingBook
    {
        /// <summary>FlyingBook.OnHandleSpell: Poxie's Rictusempra knock-back (the kill), a bean, destroyed.</summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            Global_OnHandleSpell_Rictusempra(spell, vHitLocation);
            if (PoxieBurstEmitterClass != null) Spawn(PoxieBurstEmitterClass);   // H3.CHK: the burst (FlyingBookExplode)
            SpawnABean();
            PlayOuchSound();   // H3.CHK: the death sound
            Destroy();
            return true;
        }

        // H3.CHK: FlyingBook's sounds (FlyingBook.uc; were empty).
        /// <summary>FlyingBook.PlayStartupSound: magic_book_appear (SLOT_Misc, volume 0.1 quiet / 10, pitch 0.7–1.3).</summary>
        public override void PlayStartupSound(bool bPlayQuiet = false)
            => PlaySound(new ObjRef("SoundEffects.Creatures.magic_book_appear"), SoundSlot.Misc, bPlayQuiet ? 0.1f : 10f, false, null, new FxRandom(this, 21).RandRange(0.7f, 1.3f));
        /// <summary>FlyingBook.PlayAttackSound: sparkleball_launch01–03 (SLOT_None, volume 10, pitch 0.8–1.2).</summary>
        public override void PlayAttackSound()
        {
            var fx = new FxRandom(this, 22);
            var s = new ObjRef("SoundEffects.Magic.sparkleball_launch0" + (fx.Rand(3) + 1));
            PlaySound(s, SoundSlot.None, 10f, false, null, fx.RandRange(0.8f, 1.2f));
        }
        public override void PlayTalkSound() { }
        /// <summary>FlyingBook.PlayOuchSound: magic_book_death01–03 (SLOT_Misc, volume 10, pitch 0.7–1.0).</summary>
        public override void PlayOuchSound()
        {
            var fx = new FxRandom(this, 23);
            var s = new ObjRef("SoundEffects.Creatures.magic_book_death0" + (fx.Rand(3) + 1));
            PlaySound(s, SoundSlot.Misc, 10f, false, null, fx.RandRange(0.7f, 1f));
        }
        public override void PlayMoveSound() { }
        public override void StopMoveSound() { }
        /// <summary>FlyingBook.StartAmbientSound: the flapping loop (AmbientSound magic_book_flap).</summary>
        public override void StartAmbientSound() => AmbientSound = new ObjRef("SoundEffects.Creatures.magic_book_flap");
    }

    public partial class MBookCombatManager
    {
        /// <summary>MBookCombatManager.StartFight: once; Super; the book links back; the first timer after the book's
        /// move and spit (fTimeToMove + SpitAnimTime + 0.5 s) only makes the companions shoot (not ported).</summary>
        public override void StartFight(KWPawn inLeadChar, KWPawn aBossFocus)
        {
            if (bActive) return;
            bActive = true;
            base.StartFight(inLeadChar, aBossFocus);
            book = aBossFocus as MonsterBook;
            if (book == null) return;
            book.mbcm = this;
            LeadChar = Level.PlayerHeroActor as HPHeroPawn;
            TimeOfNextComment = Level.TimeSeconds + RandRange(3f, 5f);
            Hp3Game.HudOf(LeadChar?.Controller as PlayerController)?.FadeHudItemIn(4);   // the Monster Book's health bar
            int i = 0;
            foreach (var hp in AllActors<HPHeroPawn>()) { if (i >= 3) break; HeroPawns[i++] = hp; }
            bDoComments = true;
            bFirstTimerDontSpawnPage = true;
            SetTimer(book.fTimeToMove + book.SpitAnimTime + 0.5f, false);
        }

        public override void StopFight(bool bHerosWereSuccessful)
        {
            base.StopFight(bHerosWereSuccessful);
            bDoComments = false;
            bActive = false;
            Hp3Game.HudOf(Hp3Game.GetHeroController(XLevel))?.FadeHudItemOut(4);
        }
        public override Type GetShootTargetType() => typeof(MonsterBookPage);
        public override Name GetShootTargetTag() => "MonsterBookPage";

        /// <summary>MBookCombatManager.SetSpawnTimer: from TimeBetweenPageSpawnsStart toward ...End as the book weakens.</summary>
        public virtual float SetSpawnTimer()
        {
            float t = book.TimeBetweenPageSpawnsStart + (book.TimeBetweenPageSpawnsEnd - book.TimeBetweenPageSpawnsStart) * (1f - book.Health / 100f);
            SetTimer(t, false);
            return t;
        }

        public override void Global_Tick(float dtime) { }   // battle comments (MakeAKidTalk): dialogue presentation
        public virtual void MakeAKidTalk() { }
        public override void Global_Timer() { DoTimerAction(!bFirstTimerDontSpawnPage); bFirstTimerDontSpawnPage = false; }

        /// <summary>MBookCombatManager.DoTimerAction: below MaxAllowedPages → the book spits a page; the next timer; the
        /// companions take turns (iLastTCToCast): that one's HPMBookCompanionController shoots a page that is not attacking
        /// yet after RandRange(T1, T2) (TCShouldNowShoot → stateShootAtTarget; H3.3 part 6, CompanionCombat.cs).</summary>
        public virtual void DoTimerAction(bool bSpawnAPage)
        {
            if (book == null) return;
            if (bSpawnAPage && AllActors<MonsterBookPage>().Count() < book.MaxAllowedPages) book.DoAPageSpawn();
            float T2 = SetSpawnTimer();
            if (!bSpawnAPage) T2 = Math.Max(book.TimeBeforeKidsTakeFirstShot, 0.1f);
            if (!(LeadChar is KWPawn lc)) return;
            iLastTCToCast = iLastTCToCast == 0 && lc.TrailingChar[1] != null ? 1 : 0;
            float T1 = Math.Clamp(T2 - 2f, 0f, 1f);
            T2 -= 1f;
            if (T2 < 1f) T2 = 1f;
            // "ERROR: TC's controller isn't a HPMBookCompanionController" in the original (then Accessed None): no-op here.
            (lc.TrailingChar[iLastTCToCast]?.Controller as HPMBookCompanionController)?.TCShouldNowShoot(RandRange(T1, T2));
        }
    }

    public partial class MonsterBook
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            InitValues();
            if (AlternateActorToUseForOrientation == null && !AlternateActorToUseForOrientationTag.IsNone)
                AlternateActorToUseForOrientation = AllActors<Actor>(AlternateActorToUseForOrientationTag).FirstOrDefault();
        }

        /// <summary>MonsterBook.AddAnimNotifys: AnimNotifySpitPages at frame 23 of SpitPages — called from the state code
        /// at the same time here (23/30 s) instead (labelled).</summary>
        public override void AddAnimNotifys() { }

        public virtual void InitValues()
        {
            SpitStartFrame = 21f / 60f;
            SpitEndFrame = 50f / 60f;
            SpitAnimTime = 60f / 30f;
            BookSpitAngle = 65536 / 8;
            SpitPagesAnimRate = 0.75f;
            SpitStartFrameTurn = SpitStartFrame;
            SpitEndFrameTurn = SpitEndFrame + (1f - SpitEndFrame) * 0.05f;
            if (MaxAllowedPages == 0) MaxAllowedPages = InitialPagesToSpawn;
        }

        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        public override void Global_OnEvent(Name EventName)
        {
            base.Global_OnEvent(EventName);
            if (EventName == "BeatBoss") PageDestroyed(false, true);
            else if (EventName == "Restart")
            {
                InitValues();
                foreach (var p in AllActors<MonsterBookPage>().ToList()) p.Destroy();
                GotoState("stateNotFighting");
                SpawnPagesAllAtOnce();
            }
        }

        /// <summary>MonsterBook.PageDestroyed: the player's hit costs DamageTakenPerPageHit (a companion's a quarter); at 0
        /// the battle ends: companions trail again, EventToSendOnDefeat, the manager stops (won), the pages die.</summary>
        public virtual bool PageDestroyed(bool bHurtsMonsterBook = false, bool bEndBattleNow = false)
        {
            if (!(Health > 0 || bEndBattleNow)) return false;
            Health -= bHurtsMonsterBook ? DamageTakenPerPageHit : (int)(DamageTakenPerPageHit * 0.25f);
            if (Health > 0 && !bEndBattleNow) return false;
            Health = 0;
            if (Level.PlayerHeroActor is KWPawn h)
                for (int i = 0; i < 2; i++) h.TrailingChar[i]?.KWAIController?.GotoState("stateTrailLeadChar");
            TriggerEvent(EventToSendOnDefeat, this, this);
            bBattleEnded = true;
            GotoState("stateNotFighting");
            mbcm?.StopFight(true);
            foreach (var A in AllActors<MonsterBookPage>().ToList()) A.OnEvent("dieSuicide");
            return true;
        }

        public override void Global_HeroKilled(HPHeroPawn Hero)
        {
            Hp3Game.TurnToYaw(Controller, 32768);
            bBattleEnded = true;
            GotoState("stateNotFighting");
            mbcm?.StopFight(false);
            TriggerEvent(EventToSendOnBookVictory, this, this);
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (IsInState("stateNotFighting") || IsInState("stateWaitToStart")) GotoState("StateStartup");
        }

        public virtual void DoAPageSpawn() => GotoState("stateSpawnAPage");

        /// <summary>MonsterBook.SpawnPage: a MonsterBookPage at the book (its controller flies it to its slot), air speed
        /// and damage from the book's health.</summary>
        public virtual void SpawnPage(float Position)
        {
            var A = Spawn(typeof(MonsterBookPage), this, default, Location) as MonsterBookPage;
            if (A == null) return;
            if (A.Controller is MonsterBookPageController c) c.fPosition = Position;
            A.AirSpeed = Page_AirSpeed_Start + (Page_AirSpeed_End - Page_AirSpeed_Start) * (1f - GetHealth());
            A.DamageToHarry = DamageToHarry;
            A.DamageToRonAndHermy = DamageToRonAndHermy;
            // FB1126 T31: the spawn sound (Rand(3): centre / left / right), volume 10000, radius 2000, pitch 0.7–1.2.
            string snd = Rand(3) switch { 0 => "mbom_page_spawncenter", 1 => "mbom_page_spawnleft", _ => "mbom_page_spawnright" };
            PlaySound(new ObjRef("SoundEffects.Creatures." + snd), SoundSlot.None, 10000f, false, 2000f, RandRange(0.7f, 1.2f));
        }

        /// <summary>FB1126 T31: stateWaitToStart's idle noise after MoveUp — Rand(2) groan01/02, volume 100000, pitch
        /// 1.2–1.5 (radius: TransientSoundRadius).</summary>
        internal void PlayIdleGroan()
            => PlaySound(new ObjRef(Rand(2) == 0 ? "SoundEffects.Creatures.mbom_groan01" : "SoundEffects.Creatures.mbom_groan02"), SoundSlot.None, 100000f, false, null, RandRange(1.2f, 1.5f));

        public virtual void SpawnPagesAllAtOnce()
        {
            for (NumPagesSpawned = 0; NumPagesSpawned < InitialPagesToSpawn; NumPagesSpawned++)
                SpawnPage(KWPawn.FClampScale(NumPagesSpawned, 0f, InitialPagesToSpawn - 1, -1f, 1f));
        }

        public virtual float GetPageGroundSpeed() => Page_GroundSpeed_Start + (Page_GroundSpeed_End - Page_GroundSpeed_Start) * (1f - GetHealth());
        public virtual void Global_AnimNotifySpitPages() { }

        /// <summary>MonsterBook.PickKidTarget: PercentAttackRonOrHermy % a companion (either), else the player hero.</summary>
        public virtual Actor PickKidTarget()
        {
            var h = Level.PlayerHeroActor as KWPawn;
            if (FRand() < PercentAttackRonOrHermy / 100f) { var t = FRand() < 0.5f ? h?.TrailingChar[0] : h?.TrailingChar[1]; if (t != null) return t; }
            return Level.PlayerHeroActor;
        }

        public static new Type GetCompanionCombatControllerType() => typeof(HPMBookCompanionController);

        public partial class stateWaitToStart
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (MonsterBook)a;
                if (!self.bDoIdleAnimsAndNoises) return Stop;
                switch (pc)
                {
                    case 0: self.LoopAnim("Idle", 1f, 0.3f); self.Sleep(self.RandRange(8f, 20f)); return 1;
                    case 1: self.PlayAnim("MoveUp", self.RandRange(0.8f, 1.3f), 0.3f); self.PlayIdleGroan(); self.FinishAnim(); return 0;
                }
                return Stop;
            }
        }

        public partial class stateNotFighting
        {
            public override void EndState(Actor a)
            {
                var self = (MonsterBook)a;
                if (self.FightDestTag.IsNone) return;
                var d = self.AllActors<Actor>(self.FightDestTag).FirstOrDefault();
                if (d != null) self.DoFlyTo_Actor(d, Vector.Zero, MoveType.MOVE_TYPE_EASE_FROM_AND_TO, self.fTimeToMove);
            }
            public override void BeginState(Actor a)
            {
                var self = (MonsterBook)a;
                if (self.RestDestTag.IsNone) return;
                var d = self.AllActors<Actor>(self.RestDestTag).FirstOrDefault();
                if (d != null) self.DoFlyTo_Actor(d, Vector.Zero, MoveType.MOVE_TYPE_EASE_FROM_AND_TO, self.fTimeToMove);
            }
            public override void HeroKilled(BossPawn self, HPHeroPawn Hero) { }
            public override void OnFlyToDone(KWPawn s)
            {
                var self = (MonsterBook)s;
                if (self.bBattleEnded && self.bHideAfterGoingInactive) self.bHidden = true;
                self.bBattleEnded = false;
            }
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (MonsterBook)a;   // stateNotFighting extends stateWaitToStart: the same idle code
                if (!self.bDoIdleAnimsAndNoises) return Stop;
                switch (pc)
                {
                    case 0: self.LoopAnim("Idle", 1f, 0.3f); self.Sleep(self.RandRange(8f, 20f)); return 1;
                    case 1: self.PlayAnim("MoveUp", self.RandRange(0.8f, 1.3f), 0.3f); self.PlayIdleGroan(); self.FinishAnim(); return 0;
                }
                return Stop;
            }
        }

        public partial class StateStartup
        {
            public override void BeginState(Actor a) { }

            /// <summary>StateStartup.Tick: while SpitPages plays, pages come out between SpitStartFrame and SpitEndFrame.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (MonsterBook)a;
                self.Global_Tick(dtime);
                if (self.GetAnimSequence() != "SpitPages" || self.NumPagesSpawned >= self.InitialPagesToSpawn) return;
                float f = self.GetAnimTime();
                int i2 = Math.Clamp((int)(Math.Clamp((f - self.SpitStartFrame) / (self.SpitEndFrame - self.SpitStartFrame), 0f, 1f) * self.InitialPagesToSpawn), 0, self.InitialPagesToSpawn);
                for (int i = self.NumPagesSpawned; i < i2; i++)
                {
                    self.NumPagesSpawned++;
                    self.SpawnPage(KWPawn.FClampScale(i, 0f, self.InitialPagesToSpawn - 1, -1f, 1f));
                }
            }

            static readonly string[] _labels = { "Begin", "Spawn" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (MonsterBook)a;
                float step = self.SpitAnimTime / self.SpitPagesAnimRate;
                switch (pc)
                {
                    case 0: self.Sleep(self.fTimeToMove); return 1;
                    case 1:
                        self.NumPagesSpawned = 0;
                        self.RotationRate.Yaw = (int)(self.BookSpitAngle / (self.SpitStartFrameTurn * step));
                        Hp3Game.TurnToYaw(self.Controller, self.Rotation.Yaw - self.BookSpitAngle);
                        self.PlayAnim("SpitPages", self.SpitPagesAnimRate, 0f);
                        self.PlaySound(new ObjRef("SoundEffects.Creatures.mbom_groan03"), SoundSlot.None, 10000f, false, 2000f);   // FB1126 T31
                        self.Sleep(self.SpitStartFrameTurn * step);
                        return 100;
                    case 100:
                        self.RotationRate.Yaw = (int)(self.BookSpitAngle * 2 / ((self.SpitEndFrameTurn - self.SpitStartFrameTurn) * step));
                        Hp3Game.TurnToYaw(self.Controller, self.Rotation.Yaw + self.BookSpitAngle * 2);
                        self.Sleep((self.SpitEndFrameTurn - self.SpitStartFrameTurn) * step);
                        return 101;
                    case 101:
                        self.RotationRate.Yaw = (int)(self.BookSpitAngle / ((1f - self.SpitEndFrameTurn) * step));
                        Hp3Game.TurnToYaw(self.Controller, self.Rotation.Yaw - self.BookSpitAngle);
                        self.FinishAnim();
                        return 102;
                    case 102: self.PlayAnim("MoveDown", 1f, 0.3f); self.FinishAnim(); return 103;
                    case 103:
                        // Not the original: the spit's page count is completed here when the animation data is shorter.
                        while (self.NumPagesSpawned < self.InitialPagesToSpawn) { self.SpawnPage(KWPawn.FClampScale(self.NumPagesSpawned, 0f, self.InitialPagesToSpawn - 1, -1f, 1f)); self.NumPagesSpawned++; }
                        self.Controller?.TurnToActor(self.Level.PlayerHeroActor);
                        self.mbcm?.SetTimer(0.1f, false);
                        self.GotoState("stateWaitToStart");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateSpawnAPage
        {
            /// <summary>stateSpawnAPage.AnimNotifySpitPages: enough pages to reach MinAllowedPages (at least one).</summary>
            public override void AnimNotifySpitPages(MonsterBook self)
            {
                int i = self.AllActors<MonsterBookPage>().Count();
                int Num = Math.Max(self.MinAllowedPages - i, 1);
                for (i = 0; i < Num; i++) self.SpawnPage(self.RandRange(-1f, 1f));
            }
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (MonsterBook)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("SpitPages", 1f, 0.3f);
                        // FB1126 T31: FRand() < 0.5 groan01 else groan02 (volume 10000, radius 2000, pitch 1.0–1.3).
                        self.PlaySound(new ObjRef(self.FRand() < 0.5f ? "SoundEffects.Creatures.mbom_groan01" : "SoundEffects.Creatures.mbom_groan02"), SoundSlot.None, 10000f, false, 2000f, self.RandRange(1f, 1.3f));
                        self.Sleep(23f / 30f);
                        return 1;
                    case 1:
                        self.PlaySound(new ObjRef("SoundEffects.Creatures.mbom_spitpage"), SoundSlot.None, 10000f, false, 2000f, self.RandRange(1f, 1.3f));   // FB1126 T31
                        self.AnimNotifySpitPages(); self.FinishAnim(); return 2;   // the notify at frame 23 (see AddAnimNotifys)
                    case 2: self.GotoState("stateWaitToStart"); return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class MonsterBookPage
    {
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollision(true, false, false);
            book = Owner as MonsterBook;
            CreateKWAIController();
        }

        public override void Global_Tick(float dtime)
        {
            base.Global_Tick(dtime);
            if (!bAvoidOtherPages) return;
            foreach (var A in Touching) if (A is MonsterBookPage p && p != this) Move(Normal(Location - p.Location) * 10f * dtime);
        }

        static ObjRef Snd(string s) => new ObjRef("SoundEffects." + s);

        /// <summary>MonsterBookPage.OnEvent (FB1126 T31: effects and sounds ported): Attack — the trail emitter
        /// (TrailEmitterClass, PHYS_Trailer) and door_sliding02 at pitch 0.4–0.6; die / dieLast — the explosion
        /// (ExplodeEmitterClass), Rand(3) mbom_page_death01..03 (volume 10, pitch 0.7–1.2), dieLast also death01 at
        /// 1.5–1.7 and at 0.5, destroyed; dieSuicide — SuicideExplodeEmitterClass, destroyed.</summary>
        public override void Global_OnEvent(Name E)
        {
            if (E == "Attack")
            {
                TrailEmitter = FancySpawn(TrailEmitterClass, this) as HP.Game.HP3.Engine.Emitter;
                TrailEmitter?.SetPhysics(EPhysics.PHYS_Trailer);
                PlaySound(Snd("Objects.door_sliding02"), SoundSlot.None, 1f, false, null, RandRange(0.4f, 0.6f));
            }
            else if (E == "die" || E == "dieLast")
            {
                FancySpawn(ExplodeEmitterClass);
                PlaySound(Snd("Creatures.mbom_page_death0" + (Rand(3) + 1)), SoundSlot.None, 10f, false, null, RandRange(0.7f, 1.2f));
                if (E == "dieLast")
                {
                    PlaySound(Snd("Creatures.mbom_page_death01"), SoundSlot.None, 10f, false, null, RandRange(1.5f, 1.7f));
                    PlaySound(Snd("Creatures.mbom_page_death01"), SoundSlot.None, 10f, false, null, 0.5f);
                }
                Destroy();
            }
            else if (E == "dieSuicide")
            {
                FancySpawn(SuicideExplodeEmitterClass);
                Destroy();
            }
        }

        /// <summary>MonsterBookPage.PlayFallingSound / PlayLandedSound / PlayGotFirstHitSound (FB1126 T31).</summary>
        public override void PlayFallingSound() => PlaySound(Snd("Creatures.mbom_page_spin"), SoundSlot.None, 10f, false, null, RandRange(0.7f, 1.2f));
        public virtual void PlayLandedSound() => PlaySound(Snd("Creatures.mbom_page_hitground0" + (Rand(3) + 1)), SoundSlot.None, 10f, false, null, RandRange(0.7f, 1.2f));
        public virtual void PlayGotFirstHitSound()
        {
            PlaySound(Snd("Creatures.pixie_ouch4"), SoundSlot.None, 10f, false, null, RandRange(0.4f, 0.6f));
            PlaySound(Snd("Creatures.mbom_page_hitground0" + (Rand(3) + 1)), SoundSlot.None, 3f, false, null, RandRange(0.5f, 0.7f));
        }

        /// <summary>MonsterBookPage.Touch: a hero takes its damage (harry DamageToHarry, the others DamageToRonAndHermy);
        /// the bite (walking: Rand(3) chomp01..03, else Rand(2) airattack01/02), pixie_ouch4 and crate_jostle02 (FB1126
        /// T31); the page bursts.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (!(Other is HPHeroPawn)) return;
            Other.TakeDamage(Other is harry ? DamageToHarry : DamageToRonAndHermy, this, Location, Velocity * Mass, "DamageType");
            if (Physics == EPhysics.PHYS_Walking) PlaySound(Snd("Creatures.mbom_page_chomp0" + (Rand(3) + 1)), SoundSlot.None, 10f, false, null, RandRange(0.7f, 1.2f));
            else PlaySound(Snd("Creatures.mbom_page_airattack0" + (Rand(2) + 1)), SoundSlot.None, 10f, false, null, RandRange(0.7f, 1.2f));
            PlaySound(Snd("Creatures.pixie_ouch4"), SoundSlot.None, 10f, false, null, RandRange(0.7f, 1.2f));
            PlaySound(Snd("Objects.crate_jostle02"), SoundSlot.None, 0.5f, false, null, RandRange(0.7f, 1.2f));
            OnEvent("dieSuicide");
        }

        /// <summary>MonsterBookPage.Destroyed: the trail is killed (FB1126 T31).</summary>
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            TrailEmitter?.Kill();
        }
        public static new Type GetCompanionCombatControllerType() => typeof(HPMBookCompanionController);
    }

    public partial class MonsterBookPageController
    {
        public override void Global_Possess(Pawn aPawn)
        {
            base.Global_Possess(aPawn);
            Page = aPawn as MonsterBookPage;
            GotoState("StateStartup");
        }

        /// <summary>MonsterBookPageController.OnHandleSpell (waiting): glows, grows, attacks.</summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            if (Pawn != null) { Pawn.AmbientGlow += 20; Pawn.DrawScale *= 1.35f; }
            GotoState("stateDoAttack");
            return true;
        }

        public partial class StateStartup
        {
            public override void Tick(Actor a, float dt) => ((MonsterBookPageController)a).Global_Tick(dt);

            /// <summary>StateStartup.Start: the page flies (ease-to) from the book to its slot in front of it: forward
            /// Page_DestPositionRange.X, sideways by fPosition across the Y range, up the Z range.</summary>
            public override void Start(MonsterBookPageController self)
            {
                var P = self.Pawn;
                var page = self.Page;
                if (P == null || page?.book == null) return;
                // FB1126 T31: the spawn animation Rand(3) — SpawnUpNOTRANS 40/30 s, SpawnLeftNOTRANS 45/30, SpawnRightNOTRANS
                // 30/30 — played at AnimRate (the page came out of the book without it).
                int r = self.Rand(3);
                Name AnimName = r == 0 ? "SpawnUpNOTRANS" : r == 1 ? "SpawnLeftNOTRANS" : "SpawnRightNOTRANS";
                float t = (r == 0 ? 40f : r == 1 ? 45f : 30f) / 30f * 0.4f * self.RandRange(0.8f, 1.3f);
                float AnimRate = self.RandRange(0.65f, 1f);
                P.PlayAnim(AnimName, AnimRate);
                var rForward = page.book.AlternateActorToUseForOrientation != null ? page.book.AlternateActorToUseForOrientation.Rotation : page.book.Rotation;
                rForward.Pitch = 0;
                var rSide = rForward + new Rotator(0, -16384, 0);
                var R3 = page.book.Page_DestPositionRange;
                float f = R3.Y.Min + (self.fPosition + 1f) * 0.5f * (R3.Y.Max - R3.Y.Min);
                var V = P.Location + rForward.Vector() * self.RandRange(R3.X.Min, R3.X.Max) + rSide.Vector() * (f * self.RandRange(0.9f, 1.1f))
                        + new Vector(0f, 0f, self.RandRange(R3.Z.Min, R3.Z.Max));
                var R = (V - P.Location).Rotation();
                P.SetRotation(R);
                self.TurnToRot(R);
                self.rStartRot = R;
                self.KWPawn?.DoFlyTo(V, (MoveType)3, t / AnimRate * 0.85f);
                P.SetPhysics(EPhysics.PHYS_Rotating);
            }

            public override void NotifyOnFlyToDone(KWAIController self) => self.GotoState("stateWaiting");

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { ((MonsterBookPageController)a).Start(); return Stop; }
        }

        public partial class stateWaiting
        {
            public override void BeginState(Actor a) { var s = (MonsterBookPageController)a; if (s.Page != null) s.Page.bAvoidOtherPages = true; s.Pawn?.LoopAnim("Idle", s.RandRange(0.7f, 1.4f), 0.3f); }
            public override void EndState(Actor a) { var s = (MonsterBookPageController)a; if (s.Page != null) s.Page.bAvoidOtherPages = false; }
            public override void Tick(Actor a, float dt)
            {
                var s = (MonsterBookPageController)a;
                s.Global_Tick(dt);
                if (s.Pawn != null && s.Level.PlayerHeroActor != null) s.TurnToRot(new Rotator(0, (s.Level.PlayerHeroActor.Location - s.Pawn.Location).Rotation().Yaw, 0));
            }
        }

        public partial class stateDoAttack
        {
            public override bool OnHandleSpell(HPAIController self, baseSpell spell, Vector vHitLocation, Pawn castedBy) => true;
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            /// <summary>stateDoAttack: attacking; bigger cylinder; the 'Hit' animation (faster as the book weakens); the
            /// air attack (the original's ground-attack branch is behind "if (true)").</summary>
            public override int Code(Actor a, int pc)
            {
                var s = (MonsterBookPageController)a;
                var P = s.Pawn;
                if (pc == 0)
                {
                    if (s.Page != null) s.Page.bIsAttacking = true;
                    s.Page?.PlayGotFirstHitSound();   // FB1126 T31
                    if (P != null)
                    {
                        P.SetCollisionSize(P.CollisionRadius * 1.5f, P.CollisionHeight * 1.5f);
                        P.PlayAnim("Hit", 1f + 2f * (1f - (s.Page?.book?.GetHealth() ?? 1f)), 0.1f);
                    }
                    P?.FinishAnim();
                    return 1;
                }
                s.GotoState("stateAirAttack");
                return Stop;
            }
        }

        public partial class stateAirAttack
        {
            public override void BeginState(Actor a)
            {
                var s = (MonsterBookPageController)a;
                s.Page?.SetCollisionSize(s.Page.CollisionRadius * 1.75f, s.Page.CollisionHeight * 1.75f);
                s.Pawn?.PlayAnim("HitToAttackAir", 1f, 0.1f);
                // FB1126 T31: the attack loop — AmbientSound mbom_page_groundattack, SoundRadius 100000, SoundVolume 255.
                if (s.Page != null)
                {
                    s.Page.AmbientSound = new ObjRef("SoundEffects.Creatures.mbom_page_groundattack");
                    s.Page.Ue2SoundRadius = 100000f;
                    s.Page.SoundVolume = 255;
                }
            }

            /// <summary>stateAirAttack.Tick (FB1126 T31): now and then (FRand() &lt; dt) the loop's SoundPitch 54..74.</summary>
            public override void Tick(Actor a, float dt)
            {
                var s = (MonsterBookPageController)a;
                s.Global_Tick(dt);
                if (s.FRand() < dt * 1f && s.Page != null) s.Page.SoundPitch = (byte)s.RandRange(64f - 10f, 64f + 10f);
            }

            /// <summary>stateAirAttack.OnHandleSpell: the page is destroyed; the player's hit hurts the book (the last one
            /// ends the battle).</summary>
            public override bool OnHandleSpell(HPAIController self, baseSpell spell, Vector vHitLocation, Pawn castedBy)
            {
                var s = (MonsterBookPageController)self;
                var page = s.Page;
                if (page != null) page.AmbientSound = ObjRef.None;   // FB1126 T31
                if (page?.book != null && page.book.PageDestroyed(spell.spellCaster == s.Level.PlayerHeroActor)) page.OnEvent("dieLast");
                else page?.OnEvent("die");
                s.Destroy();
                return true;
            }

            public override Vector FindTargetLoc(MonsterBookPageController self)
            {
                var A = self.Page?.book?.PickKidTarget() as HPHeroPawn ?? self.Level.PlayerHeroActor as HPHeroPawn;
                if (A != null && !A.bIsMainPlayer) self.bEnhancedAttack = true;
                return (A ?? (Actor)self.Pawn).Location + new Vector(0f, 0f, 20f);
            }

            /// <summary>stateAirAttack.DoFlyToPreAttackPos (H3.4): the enhanced attack (at a companion) first flies up and
            /// back — 70–130 UU toward the book, 20–50 toward the hero, 70–90 up — in 0.6–0.9 s (fly type 3), playing
            /// SpawnUpNOTRANS over that time.</summary>
            public override void DoFlyToPreAttackPos(MonsterBookPageController self)
            {
                var P = self.Pawn as KWPawn;
                if (P == null || self.Page?.book == null || self.Level.PlayerHeroActor == null) return;
                var V = P.Location + Normal((self.Page.book.Location - P.Location) * new Vector(1f, 1f, 0f)) * self.RandRange(70f, 130f)
                        + Normal((self.Level.PlayerHeroActor.Location - P.Location) * new Vector(1f, 1f, 0f)) * self.RandRange(20f, 50f)
                        + new Vector(0f, 0f, self.RandRange(70f, 90f));
                float t = self.RandRange(0.6f, 0.9f);
                float AnimTime = 30f / 30f;
                P.DoFlyTo(V, (MoveType)3, t, default);
                P.PlayAnim("SpawnUpNOTRANS", AnimTime / t);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            /// <summary>stateAirAttack: (enhanced attack: the detour first, waiting for the fly-to, 0.5 s) fly at the target
            /// kid (MoveTo 70 past it), then burst.</summary>
            public override int Code(Actor a, int pc)
            {
                var s = (MonsterBookPageController)a;
                var P = s.Pawn;
                switch (pc)
                {
                    case 0: P?.FinishAnim(); return 1;
                    case 1:
                        if (P == null) return Stop;
                        P.LoopAnim("AttackAir", 1f, 0.1f);
                        s.Page?.OnEvent("Attack");
                        if (s.bEnhancedAttack) { s.DoFlyToPreAttackPos(); goto case 10; }
                        goto case 3;
                    case 10:
                        if (P is KWPawn kp && kp.FlyToDel != null && !kp.FlyToDel.bDeleteMe && !kp.FlyToDel.FlyToDone()) { s.Sleep(0.1f); return 10; }
                        s.Sleep(0.5f);
                        return 3;
                    case 3:
                        if (P == null) return Stop;
                        P.SetPhysics(EPhysics.PHYS_Flying);
                        s.vTargetLoc = s.FindTargetLoc();
                        s.vTargetLoc += Normal(s.vTargetLoc - P.Location) * 70f;
                        s.MoveTo(s.vTargetLoc);
                        return 2;
                    case 2: s.Page?.OnEvent("dieSuicide"); return Stop;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>Engine.Controller.TurnToYaw (KW-UE2): TurnToRot with only the yaw (pitch/roll 0).</summary>
        public static void TurnToYaw(Controller c, int Yaw) => c?.TurnToRot(new Rotator(0, Yaw, 0));

        /// <summary>Core.Object.VRand: a random unit vector (the actor's random stream; uniform in the sphere, normalised).</summary>
        public static Vector VRand(Actor a)
        {
            Vector v;
            do v = new Vector(a.FRand() * 2f - 1f, a.FRand() * 2f - 1f, a.FRand() * 2f - 1f); while (v.SizeSquared() > 1f || v.SizeSquared() < 1e-4f);
            return v.SafeNormal();
        }
    }
}
