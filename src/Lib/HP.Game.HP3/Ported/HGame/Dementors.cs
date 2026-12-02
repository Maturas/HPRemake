using System;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

namespace HP.Game.HP3.HGame
{
    public partial class harry
    {
        public override void Global_OnEvent(Name eventName)
        {
            if (eventName == "Collapse")
            {
                if (!IsInState("DementorEncounterCollapse")) GotoState("DementorEncounterCollapse");
            }
            else if (eventName != "Wakeup") base.Global_OnEvent(eventName);
        }

        public partial class DementorEncounterCollapse
        {
            public override void BeginState(Actor actor)
            {
                var self = (harry)actor;
                self.StopCasting();
                self.bPhysicsAnimUpdate = false;
                self.KnockBackAnimName = Name.None;
                self.SetPhysics(EPhysics.PHYS_None);
                self.Acceleration = Vector.Zero;
                self.Velocity = Vector.Zero;
            }

            public override void EndState(Actor actor)
            {
                var self = (harry)actor;
                self.KnockBackAnimName = Hp3Game.Defaults<harry>(self.GetType()).KnockBackAnimName;
                self.bPhysicsAnimUpdate = true;
                self.Global_SetMovementPhysics();
            }

            public override void OnEvent(KWPawn self, Name eventName)
            {
                if (eventName == "Wakeup") self.GotoState(Name.None);
                else self.Global_OnEvent(eventName);
            }

            public override void Tick(Actor actor, float delta)
            {
                var self = (harry)actor;
                self.Global_Tick(delta);
                if (self.Physics != EPhysics.PHYS_None) self.SetPhysics(EPhysics.PHYS_None);
                self.DesiredRotation = self.Rotation;
                self.Acceleration = Vector.Zero;
                self.Velocity = Vector.Zero;
            }

            public override bool CanCastAim(HPCharacter self) => false;
            public override bool canCast(HPCharacter self) => false;
            public override bool DoJump(KWPawn self, bool updating) => true;
            public override void ChangeAnimation(KWPawn self) { }
            public override void SetMovementPhysics(Pawn self) { }

            public override void TakeDamage(Actor actor, int damage, Pawn instigator, Vector hit, Vector momentum, Name damageType)
            {
                var self = (harry)actor;
                self.Global_TakeDamage(damage, instigator, hit, momentum, damageType);
                if (self.Health <= 0 || ++self.TimeSinceLastReminder < 15) return;
                self.TimeSinceLastReminder = 0;
                self.DeliverLocalizedDialog(self.FRand() < 0.5f ? "pc_ron_ADV1DemEnc_6" : "pc_ron_ADV1DemEnc_8", true);
            }

            public override void Died(Pawn self, Pawn killer, Name damageType, Vector hit) =>
                ((harry)self).Global_Died(killer, damageType, hit);
        }
    }

    /// <summary>
    /// H3.3 part 5: the Dementor encounter of HP3_Adv1Express (0160 DemIntro → the crate puzzles → 0180 DemExit). Hand
    /// ports of HGame.DementorEncounter (work/hp3/src/HGame/DementorEncounter.uc: the puzzle states — a crate opens
    /// (DementorCrate.Expose; its AnimNotifyOpenCrate enables the lock SpellTrigger), the player hits the lock with the
    /// spell, the trigger's MultiEvents trigger the encounter → StateBetweenPuzzles: lock, bust, next puzzle; after the
    /// last puzzle EventToSendWhenPuzzleBusts[3] = DemExit), HGame.DementorCrate, HGame.DementorDoor, HGame.Dementor.
    /// Not the original (labelled): the player controller stays in PlayerWalking (HPHeroController.StateHWE_
    /// DementorEncounter extends PlayerWalking, a cross-class state the scaffold does not model — it only zeroes forward/
    /// strafe), the rotation lock cone, view shakes and frost emitters (DementorEmitter) are presentation; the FOV
    /// change is applied to the hero controller's FovAngle. Sounds (door hits, crates, door): FB1126 T32, as the original.
    /// </summary>
    public partial class DementorEncounter
    {
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();

        /// <summary>playShake: the door and the other unlocked crates shake (view shake: presentation).</summary>
        public virtual void playShake(float degree)
        {
            Door?.playShake(degree);
            // FB1126 T32: Door.PlaySound(hitSounds[Rand(Length)], SLOT_Misc, 1.0 + fPercentComplete()) — the Dementors
            // hammering on the door (dementor_doorhit01..). Rand(0) with no sounds: no draw (execRand).
            if (Door != null && hitSounds != null && hitSounds.Count > 0)
                Door.PlaySound(hitSounds[Rand(hitSounds.Count)], SoundSlot.Misc, 1f + fPercentComplete());
            for (int i = 0; i < PuzzleInfos.Count; i++)
                if (i != CurrentPuzzleIndex && !PuzzleInfos[i].bCurrentlyLocked) PuzzleInfos[i].Crate?.playShake();
        }

        public virtual void StartFrosting() { }
        public virtual void StopFrosting() { }

        public virtual void AdvanceDementor()
        {
            CurrentStepBeforeDamage++;
            if (CurrentStepBeforeDamage >= CurrentMaxStepsBeforeDamage) CurrentStepBeforeDamage = CurrentMaxStepsBeforeDamage;
        }

        public virtual int GetNextPuzzle(bool bRandom = false)
        {
            if (!bRandom)
            {
                for (int i = 0; i < PuzzleInfos.Count; i++) if (!PuzzleInfos[i].bCurrentlyLocked) return i;
                return -1;
            }
            bool bExists = false;
            int numIterations = 0;
            for (int i = 0; ; i++)
            {
                if (i == PuzzleInfos.Count) { numIterations++; if (!bExists) return -1; }
                i %= PuzzleInfos.Count;
                if (!PuzzleInfos[i].bCurrentlyLocked)
                {
                    bExists = true;
                    if (FRand() < 1f / (PuzzleInfos.Count - NumCompletePuzzles()) && (bAllowSamePuzzleInARow || i != CurrentPuzzleIndex) || numIterations > 20) return i;
                }
            }
        }

        public virtual int NumCompletePuzzles() => PuzzleInfos.Count(p => p.bCurrentlyLocked);

        /// <summary>CheckForSwitch: only with bRandomSelection (not set in Adv1Express) the puzzle changes here.</summary>
        public virtual void CheckForSwitch() { if (bRandomSelection) CurrentPuzzleIndex = GetNextPuzzle(true); }

        public virtual float fPercentComplete() => PuzzleInfos.Count > 0 ? (float)NumCompletePuzzles() / PuzzleInfos.Count : 0f;
        public virtual bool bPlayerTakeDamage() => CurrentStepBeforeDamage >= CurrentMaxStepsBeforeDamage;
        public virtual void LockPlayerRotation(bool bLock) { }   // SetRotationLockCone: not ported

        public override void Global_Destroyed()
        {
            Hp3Game.EndDementorPuzzle(this);
            var hc = Hp3Game.GetHeroController(XLevel);
            if (hc != null) hc.FovAngle = hc.DefaultFOV > 0f ? hc.DefaultFOV : 90f;
            Victim?.OnEvent("Wakeup");
        }

        static float At(System.Collections.Generic.List<float> l, int i) => l.Count == 0 ? 1f : l[Math.Clamp(i, 0, l.Count - 1)];
        static Name At(System.Collections.Generic.List<Name> l, int i) => i >= 0 && i < l.Count ? l[i] : Name.None;

        void SetPuzzle(int i, Func<PuzzleInfo, PuzzleInfo> f) { var p = PuzzleInfos[i]; PuzzleInfos[i] = f(p); }

        public partial class StateInitialSetup
        {
            /// <summary>StateInitialSetup.BeginState: the dementor, the door, harry (the victim), each puzzle's crate and
            /// lock trigger by tag; puzzle 0; 6 steps before damage.</summary>
            public override void BeginState(Actor a)
            {
                var self = (DementorEncounter)a;
                self.Dementor = self.AllActors<Dementor>().FirstOrDefault();
                self.Door = self.AllActors<DementorDoor>(self.DementorDoorTag).FirstOrDefault();
                self.Victim = self.AllActors<harry>().FirstOrDefault();
                for (int i = 0; i < self.PuzzleInfos.Count; i++)
                {
                    var tag = self.PuzzleInfos[i].LockTag;
                    var ttag = self.PuzzleInfos[i].LockTriggerTag;
                    var crate = self.AllActors<DementorCrate>().LastOrDefault(dc => dc.Tag == tag);
                    var trig = self.AllActors<Trigger>().LastOrDefault(t => t.Tag == ttag);
                    self.SetPuzzle(i, p => { p.Crate = crate; p.LockTrigger = trig; return p; });
                }
                self.CurrentPuzzleIndex = 0;
                self.CurrentMaxStepsBeforeDamage = 6;
                self.CurrentStepBeforeDamage = 1;
            }
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => a.GotoState("WaitingToStart");
        }

        public partial class WaitingToStart
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => a.GotoState(a.GetStateName(), "STarted");
            public override void Timer(Actor a) => ((DementorEncounter)a).playShake(1f);

            static readonly string[] _labels = { "Begin", "STarted" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (DementorEncounter)a;
                switch (pc)
                {
                    case 0: self.SetTimer(2f, true); return Stop;
                    case 1:
                        self.Victim?.OnEvent("Collapse");
                        // The encounter trigger can run just before the cut-scene exit names Ron as leader.
                        var ron = self.AllActors<Ron>().FirstOrDefault();
                        self.Player = (ron?.Controller as KWHeroController)
                            ?? ((ron?.Controller as KWCutController)?.PendingController as KWHeroController)
                            ?? Hp3Game.GetHeroController(self.XLevel);
                        Hp3Game.BeginDementorPuzzle(self);
                        if (self.Player?.Cursor != null) self.Player.Cursor.fLOS_Distance *= 2f;
                        self.LastPlayerState = self.Player?.GetStateName() ?? Name.None;
                        // HPHeroController.GotoState('StateHWE_DementorEncounter'): not entered (see the class note).
                        self.LockPlayerRotation(true);
                        if (self.Player != null) self.Player.FovAngle = self.EncounterFOV;
                        self.Sleep(self.fPauseBeforeFirstPuzzle);
                        return 2;
                    case 2: self.GotoState("StateFirstPuzzle"); return Stop;
                }
                return Stop;
            }
        }

        // ---- StatePuzzle and its four variants (StateFirst… extends StatePuzzle: same functions)

        static void PuzzleBegin(DementorEncounter self)
        {
            self.fCurrentAmbientHitStrength = At(self.fAmbientShakeStrength, self.NumCompletePuzzles());
            self.StartFrosting();
            self.TriggerEvent(At(self.EventToSendWhenPuzzleStarts, self.NumCompletePuzzles()), self, null);
        }

        /// <summary>StatePuzzle.Trigger (the lock trigger was hit): the door's first lock; EventToSendWhenPuzzleEnds;
        /// StateBetweenPuzzles.</summary>
        static void PuzzleTrigger(DementorEncounter self)
        {
            if (self.CurrentPuzzleIndex == 0) self.Door?.FirstLock();
            var crate = self.CurrentPuzzleIndex >= 0 && self.CurrentPuzzleIndex < self.PuzzleInfos.Count ? self.PuzzleInfos[self.CurrentPuzzleIndex].Crate : null;
            self.TriggerEvent(At(self.EventToSendWhenPuzzleEnds, self.NumCompletePuzzles()), crate, self.Dementor);
            self.GotoState("StateBetweenPuzzles");
        }

        static void PuzzleOnEvent(DementorEncounter self, Name Event)
        {
            var t = self.PuzzleInfos[self.CurrentPuzzleIndex].LockTrigger;
            if (t != null) { t.bInitiallyActive = false; t.SetCollision(false, t.bBlockActors, t.bBlockPlayers); }
            if (Event == "CrateClosed") self.CheckForSwitch();
        }

        /// <summary>StatePuzzle.Tick: while the dementor is close (bPlayerTakeDamage) harry takes DefaultFrostDamage every
        /// SecondsPerDamage.</summary>
        static void PuzzleTick(DementorEncounter self, float Delta)
        {
            if (self.bPlayerTakeDamage())
            {
                self.fTimeSinceLastDamage += Delta;
                if (self.fTimeSinceLastDamage < self.SecondsPerDamage) return;
                self.fTimeSinceLastDamage = 0f;
                self.Victim ??= self.AllActors<harry>().FirstOrDefault();
                self.Victim?.TakeDamage(self.DefaultFrostDamage, self.Dementor, self.Victim.Location, Vector.Zero, "DementorFrostDamage");
            }
            else self.fTimeSinceLastDamage = 0f;
        }

        static void Change(DementorEncounter self, bool bExpose, int i)
        {
            if (i < 0 || i >= self.PuzzleInfos.Count) return;
            self.PuzzleInfos[i].Crate?.Expose(bExpose, self.PuzzleInfos[i].LockTrigger);
        }

        public partial class StatePuzzle
        {
            public override void BeginState(Actor a) => PuzzleBegin((DementorEncounter)a);
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => PuzzleTrigger((DementorEncounter)a);
            public override void OnEvent(DementorEncounter self, Name Event) => PuzzleOnEvent(self, Event);
            public override void Tick(Actor a, float Delta) => PuzzleTick((DementorEncounter)a, Delta);
            public override void ChangeCrate(DementorEncounter self, bool bExpose, int puzzleIndex) => Change(self, bExpose, puzzleIndex);

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            /// <summary>StatePuzzle: pause; loop: bust, shake, the crate opens (EventToSendWhenPuzzleOpens), the dementor
            /// advances, open time; bust, shake, the crate closes (…Closes), closed time.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DementorEncounter)a;
                int n = self.NumCompletePuzzles();
                var crate = self.CurrentPuzzleIndex >= 0 && self.CurrentPuzzleIndex < self.PuzzleInfos.Count ? self.PuzzleInfos[self.CurrentPuzzleIndex].Crate : null;
                switch (pc)
                {
                    case 0: self.Sleep(At(self.fAvgPauseBeforePuzzle, n)); return 1;
                    case 1: self.Dementor?.PlayBust(); self.Sleep(self.fDBustAnimTime); return 100;
                    case 100:
                        self.playShake(self.fCurrentAmbientHitStrength);
                        self.Dementor?.PlayIdle();
                        Change(self, true, self.CurrentPuzzleIndex);
                        self.TriggerEvent(At(self.EventToSendWhenPuzzleOpens, n), crate, self.Dementor);
                        self.AdvanceDementor();
                        if (self.CurrentPuzzleIndex > 0 && self.FRand() < 0.3f) self.Dementor?.PlayReach();
                        self.Sleep(At(self.fAvgTimePuzzleIsOpen, n));
                        return 101;
                    case 101: self.Dementor?.PlayBust(); self.Sleep(self.fDBustAnimTime); return 102;
                    case 102:
                        self.playShake(self.fCurrentAmbientHitStrength);
                        Change(self, false, self.CurrentPuzzleIndex);
                        self.TriggerEvent(At(self.EventToSendWhenPuzzleCloses, n), crate, self.Dementor);
                        if (self.CurrentPuzzleIndex > 0 && self.FRand() < 0.3f) self.Dementor?.PlayReach();
                        self.Sleep(At(self.fAvgTimePuzzleIsClosed, n));
                        return 1;
                }
                return Stop;
            }
        }

        public partial class StateFirstPuzzle
        {
            public override void BeginState(Actor a)
            {
                var self = (DementorEncounter)a;
                PuzzleBegin(self);
                self.CurrentPuzzleIndex = 0;
                Change(self, true, 0);
            }
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => PuzzleTrigger((DementorEncounter)a);
            public override void OnEvent(DementorEncounter self, Name Event) { }
            public override void Tick(Actor a, float Delta) => PuzzleTick((DementorEncounter)a, Delta);
            public override void ChangeCrate(DementorEncounter self, bool bExpose, int puzzleIndex) => Change(self, bExpose, puzzleIndex);

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (DementorEncounter)a;
                if (pc == 0 || pc == 1) { self.Sleep(At(self.fAvgTimePuzzleIsOpen, 0)); return 100; }
                if (pc == 100) { self.playShake(self.fCurrentAmbientHitStrength); self.AdvanceDementor(); return 1; }
                return Stop;
            }
        }

        // The second/third/fourth puzzle states differ only in their timing; StateBetweenPuzzles goes to StatePuzzle, so
        // they are not entered in this level: their functions follow StatePuzzle (state code not ported).
        public partial class StateSecondPuzzle
        {
            public override void BeginState(Actor a) => PuzzleBegin((DementorEncounter)a);
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => PuzzleTrigger((DementorEncounter)a);
            public override void OnEvent(DementorEncounter self, Name Event) => PuzzleOnEvent(self, Event);
            public override void Tick(Actor a, float Delta) => PuzzleTick((DementorEncounter)a, Delta);
        }
        public partial class StateThirdPuzzle
        {
            public override void BeginState(Actor a) => PuzzleBegin((DementorEncounter)a);
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => PuzzleTrigger((DementorEncounter)a);
            public override void OnEvent(DementorEncounter self, Name Event) => PuzzleOnEvent(self, Event);
            public override void Tick(Actor a, float Delta) => PuzzleTick((DementorEncounter)a, Delta);
        }
        public partial class StateFourthPuzzle
        {
            public override void BeginState(Actor a) => PuzzleBegin((DementorEncounter)a);
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => PuzzleTrigger((DementorEncounter)a);
            public override void OnEvent(DementorEncounter self, Name Event) => PuzzleOnEvent(self, Event);
            public override void Tick(Actor a, float Delta) => PuzzleTick((DementorEncounter)a, Delta);
        }

        public partial class StateBetweenPuzzles
        {
            public override void BeginState(Actor a) { }
            public override void Tick(Actor a, float Delta) => ((DementorEncounter)a).LockPlayerRotation(true);

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            /// <summary>StateBetweenPuzzles: the lock trigger off, the crate locks (Lock), locked; shake; the crate busts
            /// (the door too after puzzle 0); EventToSendWhenPuzzleBusts[n−1] (the last: DemExit); the next puzzle (fewer
            /// steps), or the end.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DementorEncounter)a;
                int i = self.CurrentPuzzleIndex;
                var crate = i >= 0 && i < self.PuzzleInfos.Count ? self.PuzzleInfos[i].Crate : null;
                switch (pc)
                {
                    case 0:
                        if (i >= 0 && i < self.PuzzleInfos.Count)
                        {
                            var t = self.PuzzleInfos[i].LockTrigger;
                            if (t != null) { t.bInitiallyActive = false; t.bHidden = true; }
                            crate?.Lock();
                            self.SetPuzzle(i, p => { p.bCurrentlyLocked = true; return p; });
                        }
                        crate?.FinishAnim();
                        return 1;
                    case 1: self.Sleep(At(self.fTimeForShakesBetweenPuzzles, 0)); return 2;
                    case 2:
                        self.playShake(1.5f + self.fPercentComplete());
                        crate?.BustOpen();
                        if (i == 0) self.Door?.PlayBusted();
                        self.TriggerEvent(At(self.EventToSendWhenPuzzleBusts, self.NumCompletePuzzles() - 1), crate, self.Dementor);
                        self.Sleep(0.25f);
                        return 3;
                    case 3:
                        self.playShake(2f + self.fPercentComplete());
                        self.StopFrosting();
                        self.Dementor?.PlayReach();
                        self.Sleep(self.fDReachAnimTime);
                        return 4;
                    case 4:
                        self.CurrentMaxStepsBeforeDamage = 2 + (self.PuzzleInfos.Count - self.NumCompletePuzzles());
                        self.CurrentStepBeforeDamage = 1;
                        self.CheckForSwitch();   // bRandomSelection (default True): a random unlocked puzzle, −1 when none
                        self.GotoState(self.CurrentPuzzleIndex < 0 ? "StateEndEncounter" : "StatePuzzle");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class StateEndEncounter
        {
            /// <summary>StateEndEncounter: DementorEncounterEndEvent, the player's cursor reach back, harry wakes, destroyed.</summary>
            public override void BeginState(Actor a)
            {
                var self = (DementorEncounter)a;
                self.StopFrosting();
                self.TriggerEvent(self.DementorEncounterEndEvent, self, self.Dementor);
                self.LockPlayerRotation(false);
                if (self.Player?.Cursor != null) self.Player.Cursor.fLOS_Distance /= 2f;
                self.Victim?.OnEvent("Wakeup");
                self.Destroy();
            }
            public override void Tick(Actor a, float Delta) { }
        }
    }

    public partial class DementorCrate
    {
        public override void Global_PostBeginPlay() { base.Global_PostBeginPlay(); AddAnimNotifys(); }

        /// <summary>DementorCrate.AddAnimNotifys: AnimNotifyOpenCrate at FrameToExpose of OpenAnim, AnimNotifyCloseCrate at
        /// FrameToUnExpose of CloseAnim (the crate's own mesh animation).</summary>
        public override void AddAnimNotifys()
        {
            Hp3Game.AddNotifyUe2(this, OpenAnim, FrameToExpose, "AnimNotifyOpenCrate");
            Hp3Game.AddNotifyUe2(this, CloseAnim, FrameToUnExpose, "AnimNotifyCloseCrate");
        }

        // FB1126 T32: the crate sounds (SoundToPlayWhenLocked/Busted/Shaken/Closed/Opened, SLOT_None) as the original.
        public virtual void Lock() { PlayAnim(LockAnim, fLockAnimRate, 0f); TriggerEvent(EventToSendWhenLocked, this, null); PlaySound(SoundToPlayWhenLocked, SoundSlot.None); }
        public virtual void BustOpen() { PlayAnim(BustThruAnim, fBustAnimRate, 0f); TriggerEvent(EventToSendWhenBusted, this, null); PlaySound(SoundToPlayWhenBusted, SoundSlot.None); FadeOut(); }

        /// <summary>DementorCrate.AnimNotifyOpenCrate: the lock trigger becomes hittable.</summary>
        public virtual void AnimNotifyOpenCrate()
        {
            if (myTrig == null) return;
            myTrig.bInitiallyActive = true;
            myTrig.SetCollision(true, myTrig.bBlockActors, myTrig.bBlockPlayers);
        }

        public virtual void AnimNotifyCloseCrate()
        {
            if (myTrig != null) { myTrig.bInitiallyActive = false; myTrig.SetCollision(false, myTrig.bBlockActors, myTrig.bBlockPlayers); }
            foreach (var de in AllActors<DementorEncounter>()) de.OnEvent("CrateClosed");
        }

        public virtual void Expose(bool bExpose, Trigger t) { myTrig = t; GotoState(bExpose ? "Exposed" : "UnExposed"); }
        public virtual void playShake() { TriggerEvent(EventToSendWhenShaken, this, null); PlaySound(SoundToPlayWhenShaken, SoundSlot.None); PlayAnim(ShakeAnim, 1f, 0.25f); }
        public virtual void FadeOut() => GotoState("stateFadeOut");

        public partial class UnExposed
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var s = (DementorCrate)a;
                s.TriggerEvent(s.EventToSendWhenClosed, s, null);
                s.PlaySound(s.SoundToPlayWhenClosed, SoundSlot.None);   // FB1126 T32
                s.PlayAnim(s.CloseAnim, s.fCloseAnimRate, 0.15f);
                return Stop;
            }
        }

        public partial class Exposed
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var s = (DementorCrate)a;
                s.TriggerEvent(s.EventToSendWhenOpened, s, null);
                s.PlaySound(s.SoundToPlayWhenOpened, SoundSlot.None);   // FB1126 T32
                s.PlayAnim(s.OpenAnim, s.fOpenAnimRate, 0.15f);
                return Stop;
            }
        }

        public partial class stateFadeOut
        {
            public override void BeginState(Actor a) { a.Disable("Tick"); a.SetTimer(0.5f, false); }
            public override void Timer(Actor a) => a.Enable("Tick");
            public override void Tick(Actor a, float DeltaTime)
            {
                var s = (DementorCrate)a;
                if (!s.IsProbing("Tick")) return;
                s.fTotalTime += DeltaTime;
                if (s.fTotalTime >= s.fFadeOutTime) { s.Destroy(); return; }   // SetOpacity: presentation
            }
        }
    }

    public partial class DementorDoor
    {
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();
        // FB1126 T32: the door's sounds (SoundToPlayOnShake/Lock/Bust at SoundVolumes[2]/[0]/[1]).
        float SoundVolumeAt(int i) => SoundVolumes != null && i < SoundVolumes.Count ? SoundVolumes[i] : 0f;
        public virtual void playShake(float degree) { PlaySound(SoundToPlayOnShake, SoundSlot.None, SoundVolumeAt(2)); if (!bIsBusted) PlayAnim(ShakeAnim); }
        public virtual void FirstLock() { PlaySound(SoundToPlayOnLock, SoundSlot.None, SoundVolumeAt(0)); }
        public virtual void PlayBusted() { PlaySound(SoundToPlayOnBust, SoundSlot.None, SoundVolumeAt(1)); PlayAnim(BustThruAnim, 1f, 0.1f); bIsBusted = true; }
    }

    public partial class Dementor
    {
        public override void Global_SetMovementPhysics() => SetPhysics(EPhysics.PHYS_Flying);
        public virtual void Global_PlayReach() { }
        public virtual void Global_PlayBust() { }
        public override void PlayIdle() => LoopAnim(IdleAnimName, 1f, 0.3f);

        public partial class StateHWE_Encounter
        {
            public override void BeginState(Actor a) => ((Dementor)a).PlayIdle();
            public override void PlayReach(Dementor self) { if (self.reachAnims.Count > 0) self.PlayAnim(self.reachAnims[self.Rand(self.reachAnims.Count)], 1f, 0.3f); }
            public override void PlayBust(Dementor self) => self.PlayAnim(self.BustDoorAnim, 1f, 0.3f);
            public override void Tick(Actor a, float DeltaTime) => ((Dementor)a).Global_Tick(DeltaTime);
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        sealed class DementorPuzzleState
        {
            public HP.Game.HP3.HGame.DementorEncounter Active;
        }

        // Snapshot restore replaces LevelInfo and the actors it references.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LevelInfo, DementorPuzzleState> _dementorPuzzles = new();

        internal static void BeginDementorPuzzle(HP.Game.HP3.HGame.DementorEncounter encounter)
        {
            _dementorPuzzles.GetOrCreateValue(encounter.Level).Active = encounter;
        }

        internal static void EndDementorPuzzle(HP.Game.HP3.HGame.DementorEncounter encounter)
        {
            if (_dementorPuzzles.TryGetValue(encounter.Level, out var state) && state.Active == encounter)
                state.Active = null;
        }

        /// <summary>HP3 local co-op rule: Ron's controller keeps control while Harry and Hermione spectate.</summary>
        public static KWHeroController DementorPuzzleController(World world)
        {
            if (world?.Level == null) return null;
            return _dementorPuzzles.GetValue(world.Level, level => new DementorPuzzleState
            {
                Active = level.XLevel.AllActors<HP.Game.HP3.HGame.DementorEncounter>().FirstOrDefault(encounter => encounter.Player != null),
            }).Active?.Player;
        }

        /// <summary>UE2 Actor.AddNotify on an actor's own mesh (as HPHeroPawn.AddNotifyUe2): Frame / NumFrames, once.</summary>
        public static void AddNotifyUe2(Actor a, Name Sequence, float Frame, Name Notify)
            => a.XLevel?.Ue2AddNotify(a.Mesh, Sequence, Frame, Notify);   // H3.8 rule; logged for snapshots (H3.11)
    }
}
