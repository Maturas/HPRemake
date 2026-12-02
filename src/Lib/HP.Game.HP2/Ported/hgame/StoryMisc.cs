using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.10 (hp2boss): the small story classes of H2.9 §5 items 6–8 and the Triggers subclasses still stubbed.
// Sources: work/hp2/src/hgame/{Pig, Snape, SpiderDead, Adv1TutManager, TriggeredViewFlash, hideTrigger, ChristaTrigger1,
// DestroyTrigger, DisableTrigger, EkocTrigger, NoFallingDamageTrigger, TriggerSetBaseCharOnPatrolPath, ResolveHPointTies,
// CeremonySTextures, TriggerChangeActorMesh, TriggerChangeActorProps, TriggerSpwnBsChrOnPPnt, ReroutePatrolPointTrigger,
// WarnTrigger, SpellChallengeTrigger, GiveHousePoints}.uc and work/hp2/src/Engine/{MessageTrigger, ParticleTrigger}.uc
// (Engine classes the scaffold does not generate: the instances were plain Triggers / Dispatchers before).
// Debug output (ClientMessage, cm, Log) is left out.

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.Pig (the Grounds/Grandstaircase pigs near the sleeping Goyle): it snorts at random; once a second,
    /// Harry in sight within SightRadius makes it squeal (sometimes only, with bLessFrequentSquealing) — waking Goyle;
    /// Rictusempra stuns it (it squeals too).
    /// </summary>
    public partial class Pig
    {
        static readonly string[] _begin = { "Begin" };

        /// <summary>hgame.Pig.PostBeginPlay (no Super): the last SleepingGoyle.</summary>
        public override void Global_PostBeginPlay()
        {
            SlGoyle = null;
            foreach (var sg in AllActors<SleepingGoyle>()) SlGoyle = sg;
        }

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (IsInState("stateSqueal") || IsInState("stateStun")) return;
            if (Rand(30) == 0) PlaySoundSnort();
            fCurrTime += DeltaTime;
            if (fCurrTime < 1.0f) return;
            fCurrTime = 0.0f;
            if (VSize(Location - PlayerHarry.Location) < SightRadius)
                if (LineOfSightTo(PlayerHarry) && (!bLessFrequentSquealing || (bLessFrequentSquealing && Rand(7) == 0)))
                    GotoState("stateSqueal");
        }

        public virtual void PlaySoundSnort()
        {
            int r = Rand(10);
            PlaySound(new ObjRef("HPSounds.Critters_sfx.Pig_snort" + (r + 1).ToString("00")), SoundSlot.None);
        }

        public virtual void PlaySoundSqueal() => PlaySound(new ObjRef("HPSounds.Critters_sfx.pig_squeal1"), SoundSlot.None, null, false, null, RandRange(0.8f, 1.1f));

        public override bool HandleSpellRictusempra(baseSpell spell, Vector vHitLocation)
        {
            GotoState("stateStun");
            return true;
        }

        /// <summary>state stateSqueal: stop, face Harry, squeal; Goyle stirs; patrol again.</summary>
        public partial class stateSqueal
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Pig)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.TurnTo(self.PlayerHarry.Location);
                        return 1;
                    case 1:
                        self.DesiredRotation.Yaw = self.Rotation.Yaw;
                        self.PlaySoundSqueal();
                        self.PlayAnim("Squeal");
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.SlGoyle?.PigWakeGoyle();   // Accessed None in the original without a SleepingGoyle
                        self.GotoState("patrol");
                        return StateNode.Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateStun: stop, squeal, the react anim; Goyle stirs; patrol again.</summary>
        public partial class stateStun
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Pig)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.PlaySoundSqueal();
                        self.PlayAnim("React");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.SlGoyle?.PigWakeGoyle();
                        self.GotoState("patrol");
                        return StateNode.Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.Snape (the patrolling Snape of the hubs): while patrolling, not in a cut scene and with Gryffindor
    /// points to lose, once a second Harry in sight within SightRadius makes him walk to Harry; bumping Harry he captures
    /// him, says one of six lines (−0/5/10/15/20/0 points) and deducts the points (not below 0).
    /// </summary>
    public partial class Snape
    {
        static readonly string[] _begin = { "Begin" };

        StatusGroup HousePoints() => PlayerHarry.managerStatus?.GetStatusGroup(typeof(StatusGroupHousePoints));

        public virtual void AdjustHousePoints(int Points)
        {
            if (Points == 0) return;
            int Count = HousePointsCount();
            if (Count + Points < 0) Points = -Count;
            HousePoints()?.IncrementCount(typeof(StatusItemGryffindorPts), Points);
        }

        public virtual int HousePointsCount() => HousePoints()?.GetStatusItem(typeof(StatusItemGryffindorPts))?.nCount ?? 0;

        static readonly (string id, int pts)[] _lines =
        {
            ("PC_Snp_SnpDeductHP_03", 0), ("PC_Snp_SnpDeductHP_04", 5), ("PC_Snp_SnpDeductHP_05", 10),
            ("PC_Snp_SnpDeductHP_06", 15), ("PC_Snp_SnpDeductHP_07", 20), ("PC_Snp_SnpDeductHP_08", 0),
        };

        public virtual float PlaySnapeSoundText()
        {
            var (id, pts) = _lines[Rand(6)];
            float duration = DeliverLocalizedDialog(id, true, 0.0f);
            iPointsToDeduct = pts;
            return duration;
        }

        public override void Global_PreBeginPlay() => base.Global_PreBeginPlay();

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (GetStateName() != new Name("patrol")) return;
            if (PlayerHarry.CutNotifyActor != null) return;
            if (HousePointsCount() <= 0) return;
            fCurrTime += DeltaTime;
            if (fCurrTime < fWaitTime) return;
            fCurrTime = 0.0f;
            fWaitTime = 1.0f;
            if (VSize(Location - PlayerHarry.Location) < SightRadius && LineOfSightTo(PlayerHarry))
            {
                vLastLocation = Location;
                GotoState("stateGotoHarry");
            }
        }

        public override void Global_Bump(Actor Other)
        {
            if (Other != PlayerHarry) return;
            if (GetStateName() != new Name("stateGotoHarry")) return;
            GotoState("stateSaySomething");
        }

        /// <summary>state stateSaySomething: capture Harry, the line with a talk anim, an idle second, release, the deduction.</summary>
        public partial class stateSaySomething
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Snape)a;
                var h = self.PlayerHarry;
                switch (pc)
                {
                    case 0:
                        self.fWaitTime = 10.0f;
                        if (h.CutNotifyActor != null) goto case 10;
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.TurnTo(h.Location);
                        return 1;
                    case 1:
                        h.CutCommand("Capture", "");
                        h.CutNotifyActor = self;
                        self.fDuration = self.PlaySnapeSoundText();
                        switch (self.Rand(3))
                        {
                            case 0: self.LoopAnim("talk_rhand"); break;
                            case 1: self.LoopAnim("talk_lhand"); break;
                            case 2: self.LoopAnim("talk_bothhands"); break;
                        }
                        self.Sleep(self.fDuration - 1);
                        return 2;
                    case 2:
                        self.FinishAnim();
                        return 3;
                    case 3:
                        self.LoopAnim("Idle");
                        self.Sleep(1.0f);
                        return 4;
                    case 4:
                        self.FinishAnim();
                        return 5;
                    case 5:
                        h.CutCommand("Release", "");
                        h.CutNotifyActor = null;
                        self.AdjustHousePoints(-self.iPointsToDeduct);
                        goto case 10;
                    case 10:
                        self.GotoState("patrol");
                        return StateNode.Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateGotoHarry: walk to where Harry is; patrol again (a bump on the way says something).</summary>
        public partial class stateGotoHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Snape)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Walk");
                        self.MoveTo(self.PlayerHarry.Location);
                        return 1;
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.GotoState("patrol");
                        return StateNode.Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.SpiderDead (a dead-looking small spider that patrols): ignores cut-scene capture.</summary>
    public partial class SpiderDead
    {
        public override void PlayerCutCapture() { }
        public override void PlayerCutRelease() { }

        /// <summary>state StartPatrolling: walk (×1.2), patrol.</summary>
        public partial class StartPatrolling
        {
            static readonly string[] _begin = { "Begin" };
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                a.LoopAnim("Walk", 1.2f);
                a.GotoState("patrol");
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.Adv1TutManager (Adv1Willow's movement tutorial with Ron): triggered, it waits until Harry's camera
    /// looks at Ron (within LookAtRonConeAngle), sends Event_HarrySeesRon; then for forward, backward, strafe left and
    /// strafe right in turn: a trigger unlocks that direction, pushing it (harry.PlayerMove calls the *Pushed functions)
    /// completes the step — half a second later it is locked again and its event sent; a last trigger unlocks all four.
    /// </summary>
    public partial class Adv1TutManager
    {
        static readonly string[] _begin = { "Begin" };

        public override void Global_PostBeginPlay()
        {
            foreach (var r in AllActors<Ron>()) { Ron = r; break; }
            foreach (var h in AllActors<harry>()) { PlayerHarry = h; h.Adv1TutManager = this; break; }
        }

        public virtual void Global_ForwardPushed() { }
        public virtual void Global_BackwardPushed() { }
        public virtual void Global_StrafeLeftPushed() { }
        public virtual void Global_StrafeRightPushed() { }

        public partial class stateStart
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => a.GotoState("stateWaitForHarryLookAtRon");
        }

        public partial class stateWaitForHarryLookAtRon
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Adv1TutManager)a;
                switch (pc)
                {
                    case 0:
                        {
                            var cam = self.PlayerHarry.Cam;
                            if (Vector.Dot(Normal(self.Ron.Location - cam.Location), cam.Rotation.Vector()) > (float)System.Math.Cos(self.LookAtRonConeAngle * 2 * 3.1416f / 360))
                            {
                                self.TriggerEvent(self.Event_HarrySeesRon, self, self.PlayerHarry);
                                self.GotoState("stateWaitForHarryMoveForward");
                                return StateNode.Stop;
                            }
                        }
                        self.Sleep(0.1f);
                        return 0;
                }
                return Stop;
            }
        }

        /// <summary>The four movement steps share one shape: wait (0.1 s polls) for bConditionMet, 0.5 s, lock, event, next.</summary>
        static int Step(Adv1TutManager self, int pc, System.Action<harry> relock, Name ev, string next)
        {
            switch (pc)
            {
                case 0:
                    self.Sleep(0.1f);
                    return 1;
                case 1:
                    if (!self.bConditionMet) goto case 0;
                    self.Sleep(0.5f);
                    return 2;
                case 2:
                    relock(self.PlayerHarry);
                    self.TriggerEvent(ev, self, self.PlayerHarry);
                    self.GotoState(next);
                    return StateNode.Stop;
            }
            return StateNode.Stop;
        }

        static void Reset(Actor a)
        {
            var self = (Adv1TutManager)a;
            self.bTriggerReceived = false;
            self.bConditionMet = false;
        }

        public partial class stateWaitForHarryMoveForward
        {
            public override void BeginState(Actor a) => Reset(a);
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Adv1TutManager)a;
                self.bTriggerReceived = true;
                self.PlayerHarry.bLockOutForward = false;
            }
            public override void ForwardPushed(Adv1TutManager self) { if (self.bTriggerReceived) self.bConditionMet = true; }
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Step((Adv1TutManager)a, pc, h => h.bLockOutForward = true, ((Adv1TutManager)a).Event_PushForward, "stateWaitForHarryMoveBackward");
        }

        public partial class stateWaitForHarryMoveBackward
        {
            public override void BeginState(Actor a) => Reset(a);
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Adv1TutManager)a;
                self.bTriggerReceived = true;
                self.PlayerHarry.bLockOutBackward = false;
            }
            public override void BackwardPushed(Adv1TutManager self) { if (self.bTriggerReceived) self.bConditionMet = true; }
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Step((Adv1TutManager)a, pc, h => h.bLockOutBackward = true, ((Adv1TutManager)a).Event_PushBackward, "stateWaitForHarryStrafeLeft");
        }

        public partial class stateWaitForHarryStrafeLeft
        {
            public override void BeginState(Actor a) => Reset(a);
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Adv1TutManager)a;
                self.bTriggerReceived = true;
                self.PlayerHarry.bLockOutStrafeLeft = false;
            }
            public override void StrafeLeftPushed(Adv1TutManager self) { if (self.bTriggerReceived) self.bConditionMet = true; }
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Step((Adv1TutManager)a, pc, h => h.bLockOutStrafeLeft = true, ((Adv1TutManager)a).Event_PushStrafeLeft, "stateWaitForHarryStrafeRight");
        }

        public partial class stateWaitForHarryStrafeRight
        {
            public override void BeginState(Actor a) => Reset(a);
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Adv1TutManager)a;
                self.bTriggerReceived = true;
                self.PlayerHarry.bLockOutStrafeRight = false;
            }
            public override void StrafeRightPushed(Adv1TutManager self) { if (self.bTriggerReceived) self.bConditionMet = true; }
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Step((Adv1TutManager)a, pc, h => h.bLockOutStrafeRight = true, ((Adv1TutManager)a).Event_PushStrafeRight, "stateKeepHarryLocked");
        }

        public partial class stateKeepHarryLocked
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var h = ((Adv1TutManager)a).PlayerHarry;
                h.bLockOutForward = false;
                h.bLockOutBackward = false;
                h.bLockOutStrafeLeft = false;
                h.bLockOutStrafeRight = false;
                a.GotoState("stateDone1");
            }
        }
    }

    /// <summary>Hand port of hgame.TriggeredViewFlash (not placed in the shipped maps): a full flash on the first player.</summary>
    public partial class TriggeredViewFlash
    {
        public virtual void FIndPlayer()
        {
            foreach (var p in AllActors<PlayerPawn>()) { Player = p; break; }
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (Player == null) FIndPlayer();
            Player?.ClientFlash(1.0f, new Vector(980.0f, 808.0f, 300.0f));
        }
    }

    /// <summary>The Trigger.Touch/Trigger tail several hgame triggers repeat: the special goal, once only / the repeat timer.</summary>
    static class TriggerTail
    {
        public static void Finish(Trigger t, Actor Other)
        {
            if (Other is Pawn p && p.SpecialGoal == t) p.SpecialGoal = null;
            if (t.bTriggerOnceOnly) t.SetCollision(false, t.bBlockActors, t.bBlockPlayers);
            else if (t.RepeatTriggerTime > 0) t.SetTimer(t.RepeatTriggerTime, false);
        }

        /// <summary>The ReTriggerDelay gate: false while the delay has not passed (else TriggerTime is now).</summary>
        public static bool Delay(Trigger t)
        {
            if (t.ReTriggerDelay > 0)
            {
                if (t.Level.TimeSeconds - t.TriggerTime < t.ReTriggerDelay) return false;
                t.TriggerTime = t.Level.TimeSeconds;
            }
            return true;
        }
    }

    /// <summary>
    /// Hand port of hgame.hideTrigger: triggered or touched (relevant toucher), every actor tagged Event is hidden
    /// (bUnHide: shown) and its player blocking follows its visibility (SetCollision's omitted arguments keep the
    /// actor's current values: the native's optional defaults).
    /// </summary>
    public partial class hideTrigger
    {
        void Apply()
        {
            if (Event.IsNone) return;
            foreach (var A in AllActors<Actor>(Event))
            {
                A.bHidden = !bUnHide;
                A.SetCollision(A.bCollideActors, A.bBlockActors, !A.bHidden);
            }
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (!TriggerTail.Delay(this)) return;
            Apply();
            TriggerTail.Finish(this, Other);
        }

        public override void Global_Touch(Actor Other)
        {
            if (!IsRelevant(Other)) return;
            if (!TriggerTail.Delay(this)) return;
            Apply();
            TriggerTail.Finish(this, Other);
        }
    }

    /// <summary>Hand port of hgame.ChristaTrigger1: Harry or the named mover; the mover re-arms Event's cut scenes (play once again).</summary>
    public partial class ChristaTrigger1
    {
        public override bool IsRelevant(Actor Other) => Other is harry || Other.ObjectName == MatchingMoversObjectName;

        public override void Activate(Actor Other, Pawn Instigator)
        {
            if (Other.ObjectName == MatchingMoversObjectName)
                foreach (var A in AllActors<CutScene>(Event))
                {
                    A.bPlayOnce = true;
                    A.nPlayedCount = 0;
                }
            base.Activate(Other, Instigator);
        }
    }

    /// <summary>Hand port of hgame.DestroyTrigger: destroys the actors tagged Events[0..7] — triggered (bActivatedByTrigger) or touched (then itself too).</summary>
    public partial class DestroyTrigger
    {
        void DestroyAll()
        {
            for (int I = 0; I < 8; I++)
                if (!Events[I].IsNone)
                    foreach (var A in AllActors<Actor>(Events[I])) A.Destroy();
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bActivatedByTrigger) DestroyAll();
        }

        public virtual void PassThru(Actor Other)
        {
            DestroyAll();
            Destroy();
        }

        public override void Global_Touch(Actor Other)
        {
            if (!IsRelevant(Other)) return;
            DestroyAll();
            Destroy();
        }
    }

    /// <summary>Hand port of hgame.DisableTrigger: triggered or touched by player 1, the first actor tagged Event gets TriggerDisable.</summary>
    public partial class DisableTrigger
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger(Other);

        public override void Global_Touch(Actor Other)
        {
            if (Other == Level.PlayerHarryActor) ProcessTrigger(Other);
        }

        public virtual void ProcessTrigger(Actor Other)
        {
            Actor sp = null;
            if (!Event.IsNone) foreach (var a in AllActors<Actor>(Event)) { sp = a; break; }
            sp?.TriggerDisable();
        }
    }

    /// <summary>
    /// Hand port of hgame.EkocTrigger: activates only while Localize("LevelEnable", "Enable", "ABC") is found (a missing
    /// key comes back as "&lt;?...?&gt;", containing '&lt;').
    /// </summary>
    public partial class EkocTrigger
    {
        public override void Activate(Actor Other, Pawn Instigator)
        {
            string ekoc = XLevel?.Localize("LevelEnable", "Enable", "ABC") ?? "<";
            if (ekoc.IndexOf("<", System.StringComparison.Ordinal) < 0) base.Activate(Other, Instigator);
        }
    }

    /// <summary>Hand port of hgame.NoFallingDamageTrigger: player 1 takes no falling damage for a second.</summary>
    public partial class NoFallingDamageTrigger
    {
        public override void Activate(Actor Other, Pawn Instigator)
        {
            if (Level.PlayerHarryActor is harry h) h.NoFallingDamageTimer = 1.0f;
        }
    }

    /// <summary>Hand port of hgame.TriggerSetBaseCharOnPatrolPath: the HPawns tagged Event patrol from the named point.</summary>
    public partial class TriggerSetBaseCharOnPatrolPath
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        public override void Global_Touch(Actor Other)
        {
            if (bAlsoTriggerBaseChar) base.Global_Touch(Other);
            ProcessTrigger();
        }

        public virtual void ProcessTrigger()
        {
            Engine.PatrolPoint dp = null;
            foreach (var p in AllActors<Engine.PatrolPoint>()) if (p.ObjectName == DestPatrolPoint_ObjectName) { dp = p; break; }
            if (dp == null) return;
            foreach (var A in AllActors<HPawn>(Event))
            {
                A.firstPatrolPointObjectName = DestPatrolPoint_ObjectName;
                A.ePatrolType = HPawn.enumPatrolType.PATROLTYPE_PATROL_POINTS;
                A.bGoBackToLastNavPoint = false;
                A.navP = null;
                A.tempNavP = null;
                A.LastNavP = null;
                A.GotoState("patrol");
            }
        }
    }

    /// <summary>Hand port of hgame.ResolveHPointTies (GreatHall_G): the house points' ties resolved, the score textures re-armed.</summary>
    public partial class ResolveHPointTies
    {
        public override void Activate(Actor Other, Pawn Instigator)
        {
            var PlayerHarry = Level.PlayerHarryActor as harry;
            (PlayerHarry?.managerStatus?.GetStatusGroup(typeof(StatusGroupHousePoints)) as StatusGroupHousePoints)?.ResolveTies();
            foreach (var c in AllActors<CeremonySTextures>()) c.EnsureTexturesInitialized();
        }
    }

    /// <summary>
    /// Hand port of hgame.CeremonySTextures (GreatHall_G's house-score banners). Not the original (presentation): the
    /// scripted textures' NotifyActor and RenderTexture (the score text drawn on the banners) are the renderer's; only the
    /// timer is kept.
    /// </summary>
    public partial class CeremonySTextures
    {
        public override void Global_Timer()
        {
            if (Level.PlayerHarryActor is harry) SetTimer(0.0f, false);
        }

        public override void Global_BeginPlay()
        {
            SetSTexturesNotifyActor(this);
            SetTimer(0.1f, true);
        }

        public override void Global_PostBeginPlay() { }
        public override void Global_Destroyed() => SetSTexturesNotifyActor(null);
        public virtual void RenderTexture(ObjRef Tex) { }
        public virtual void SetSTexturesNotifyActor(Actor aSet) { }
        public virtual void EnsureTexturesInitialized() => SetSTexturesNotifyActor(this);
    }
}

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of Engine.MessageTrigger (Entryhall_hub's LumosOff trigger): activated, every Pawn tagged Event gets
    /// OnEvent(nOnEvent). Without this class the instance was a plain Trigger and triggered harry instead.
    /// </summary>
    public partial class MessageTrigger : Trigger
    {
        public Name nOnEvent;

        public override void Activate(Actor Other, Pawn Instigator)
        {
            if (nOnEvent.IsNone) return;
            foreach (var A in AllActors<Pawn>(Event)) A.OnEvent(nOnEvent);
        }
    }

    /// <summary>
    /// Hand port of Engine.ParticleTrigger (a Dispatcher whose out events toggle particle emitters: Adv3's ecto streams,
    /// Adv7's change-Harry effect, the Entryhall wand sparkle): each OutEvents[i] after OutDelays[i] toggles the ParticleFX
    /// tagged with it (bParticleInstant: their visibility, else their emission).
    /// </summary>
    public partial class ParticleTrigger : Dispatcher
    {
        public bool bParticleInstant;

        public virtual void Activate(Name EventName)
        {
            foreach (var P in AllActors<ParticleFX>(EventName))
            {
                if (bParticleInstant) P.bHidden = !P.bHidden;
                else P.EnableEmission(!P.bEmit);
            }
        }

        [State]
        public new class Dispatch : ActorState
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (ParticleTrigger)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("Trigger");
                        self.i = 0;
                        goto case 100;
                    case 100:
                        while (self.i < self.OutEvents.Length && self.OutEvents[self.i].IsNone) self.i++;
                        if (self.i >= self.OutEvents.Length) { self.Enable("Trigger"); return Stop; }
                        self.Sleep(self.OutDelays[self.i]);
                        return 101;
                    case 101:
                        self.Activate(self.OutEvents[self.i]);
                        self.i++;
                        return 100;
                }
                return Stop;
            }
        }
    }
}
