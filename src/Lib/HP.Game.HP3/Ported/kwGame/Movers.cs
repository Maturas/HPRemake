using System;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// H3.3 part 5: hand ports of kwGame.KWMover (work/hp3/src/kwGame/KWMover.uc: relevance, key-frame events,
    /// corral movers), kwGame.ElevatorMover (step through key frames on request, ElevatorTriggerGradual) and
    /// kwGame.ElevatorTrigger (touch/trigger → ElevatorMover.MoveKeyframe) — the Dementor car's bars (MoveBarsA/B).
    /// Not ported (labelled): KWMover's 24-key InterpolateTo variant (HP.Sim keeps 8 keys; no HP3_Adv1Express mover uses
    /// more) and its rotation-direction unwrap (bKeepRotationDirection: none set here); persistence.
    /// </summary>
    public partial class KWMover
    {
        public virtual bool MoverMoves() => bInterpolating;

        /// <summary>
        /// H3.11: kwGame.KWMover.InterpolateTo — Engine.Mover's (HP.Sim Mover.InterpolateTo) plus, for a fresh move from
        /// the last key back to key 0, bKeepRotationDirection 1/3/2 keeps turning the same way (OldRot yaw/pitch/roll −
        /// 65536 when key 0's angle is below the last key's). **Not the original:** HP.Sim movers keep 8 keys (KW clamps
        /// to 24); the Express's movers have 2. HP.Sim's mover states still call the Engine version (non-virtual there).
        /// </summary>
        public new virtual void InterpolateTo(byte NewKeyNum, float Seconds)
        {
            byte cur = KeyNum;
            int nk = Math.Clamp((int)NewKeyNum, 0, 23);
            bool reverse = nk == PrevKeyNum && KeyNum != PrevKeyNum;
            base.InterpolateTo((byte)nk, Seconds);
            if (reverse || nk != 0 || cur != NumKeys - 1) return;
            int dir = (int)bKeepRotationDirection;
            var r = OldRot;
            if (dir == 1 && KeyRot[0].Yaw < KeyRot[cur].Yaw) r.Yaw = Rotation.Yaw - 65536;
            else if (dir == 3 && KeyRot[0].Pitch < KeyRot[cur].Pitch) r.Pitch = Rotation.Pitch - 65536;
            else if (dir == 2 && KeyRot[0].Roll < KeyRot[cur].Roll) r.Roll = Rotation.Roll - 65536;
            OldRot = r;
            SimOldRotYaw = OldRot.Yaw; SimOldRotPitch = OldRot.Pitch; SimOldRotRoll = OldRot.Roll;
        }

        /// <summary>KWMover.Tick: Super; a corral mover holds the hero (StateNoPawnMoveCanTurn) while it moves him.</summary>
        public override void Global_Tick(float Delta)
        {
            base.Global_Tick(Delta);
            if (!bCorralMover) return;
            var Hero = Level.PlayerHeroActor;
            if (Hero?.Controller == null) return;
            if (!bCorraledFlag && Hero.Base == this && MoverMoves()) { bCorraledFlag = true; Hero.Controller.GotoState("StateNoPawnMoveCanTurn"); }
            if (bCorraledFlag && !MoverMoves()) { bCorraledFlag = false; Hero.Controller.GotoState("PlayerWalking"); }
        }

        /// <summary>KWMover.IsRelevant: projectiles ask IsRelevantToMover (spell targets); BT_PawnBump: pawns of mass ≥ 10;
        /// BT_PlayerBump: player pawns; else all.</summary>
        public override bool IsRelevant(Actor Other)
        {
            var P = Other as Pawn;
            if (bProjTarget && Other is Projectile) return Other.IsA("baseSpell");   // baseSpell.IsRelevantToMover: true (LumosLight: false)
            if (BumpType == EBumpType.BT_PawnBump) return P != null && Other.Mass >= 10f;
            if (BumpType == EBumpType.BT_PlayerBump) return P != null && P.IsPlayerPawn();
            return true;
        }

        /// <summary>KWMover.KeyFrameReached: Super; KeyEvent[KeyNum].</summary>
        public override void KeyFrameReached()
        {
            base.KeyFrameReached();
            if (KeyNum < KeyEvent.Count) TriggerEvent(KeyEvent[KeyNum], this, null);
        }

        public virtual void SavePersistentData() { }
        public virtual void RestorePersistentData() { }
        public virtual void PostPersistentDataRestored() { }
    }

    public partial class LoopMover
    {
        public override void Global_BeginPlay()
        {
            KeyNum = 0;
            base.Global_BeginPlay();
        }

        public override void DoOpen()
        {
            bOpening = true;
            bDelaying = false;
            InterpolateTo((byte)NextKeyNum, MoveTime);
            PlaySound(OpeningSound, SoundSlot.None);
            AmbientSound = MoveAmbientSound;
        }

        public override void KeyFrameReached()
        {
            if (!IsInState("LoopMove")) base.KeyFrameReached();
        }

        public override void InterpolateEnd(Actor Other)
        {
            if (!IsInState("LoopMove")) base.InterpolateEnd(Other);
        }

        public partial class LoopMove
        {
            public override void BeginState(Actor a) => ((LoopMover)a).bOpening = false;

            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var mover = (LoopMover)a;
                if (mover.bLooping)
                {
                    UnTrigger(a, Other, EventInstigator);
                    return;
                }

                mover.bLooping = true;
                mover.SavedTrigger = Other;
                mover.Instigator = EventInstigator;
                Other?.BeginEvent();
                mover.GotoState("LoopMove", "Open");
            }

            public override void UnTrigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var mover = (LoopMover)a;
                mover.bLooping = false;
                mover.SavedTrigger = Other;
                mover.Instigator = EventInstigator;
                mover.GotoState("LoopMove", "InactiveState");
            }

            public override float GetPauseTime(LoopMover self) => self.PauseTimes[self.KeyNum];

            static readonly string[] _labels = { "Begin", "Open", "Close", "InactiveState" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var mover = (LoopMover)a;
                switch (pc)
                {
                    case 1:
                    case 2:
                        if (!mover.bTriggerToggle) mover.Disable("Trigger");
                        int keyCount = Math.Min(mover.NumKeys, mover.KeyPos.Length);
                        if (keyCount < 2) return Stop;
                        mover.NextKeyNum = (mover.KeyNum + 1) % keyCount;
                        mover.PrevKeyNum = mover.KeyNum;
                        mover.DoOpen();
                        mover.FinishInterpolation();
                        return 100;
                    case 100:
                        mover.FinishedOpening();
                        float pause = GetPauseTime(mover);
                        if (pause > 0) mover.Sleep(pause);
                        return 1;
                    case 3:
                        mover.FinishInterpolation();
                        return 101;
                    case 101:
                        mover.FinishedOpening();
                        return Stop;
                    default:
                        return Stop;
                }
            }
        }
    }

    public partial class ElevatorMover
    {
        public override void Global_BeginPlay() { base.Global_BeginPlay(); bMoveKey = true; }

        /// <summary>ElevatorMover.MoveKeyframe: toward NewKeyNum one key at a time (MoveTimeInterval per key) in
        /// ElevatorTriggerGradual; ignored while moving.</summary>
        public virtual void MoveKeyframe(int NewKeyNum, float newMoveTime)
        {
            if (!bMoveKey) return;
            NextKeyNum = NewKeyNum;
            if (NextKeyNum < KeyNum) { MoveDirection = -1; MoveTimeInterval = newMoveTime / (KeyNum - NextKeyNum); GotoState("ElevatorTriggerGradual", "ChangeFrame"); }
            if (NextKeyNum > KeyNum) { MoveDirection = 1; MoveTimeInterval = newMoveTime / (NextKeyNum - KeyNum); GotoState("ElevatorTriggerGradual", "ChangeFrame"); }
        }

        float StepTime() => bUseTriggerMoveTime ? MoveTimeInterval : MoveTime;

        /// <summary>
        /// hp3content6: the events ElevatorTriggerGradual overrides — KeyFrameReached (TriggerEvent KeyEvent[KeyNum]) and
        /// InterpolateEnd (nothing) — dispatched to the state (HP.Sim declares them as plain methods, so the generated
        /// state could not; without this, Engine.Mover.InterpolateEnd chained on to the next key and the HP3_Ch2Draconifors
        /// statue turntable EV1-4 ran past its target key to key 7).
        /// </summary>
        public override void KeyFrameReached()
        {
            if (StateNode is ElevatorTriggerGradual g) { g.KeyFrameReached(this); return; }
            base.KeyFrameReached();
        }

        public override void InterpolateEnd(Actor Other)
        {
            if (StateNode is ElevatorTriggerGradual g) { g.InterpolateEnd(this, Other); return; }
            base.InterpolateEnd(Other);
        }

        /// <summary>ElevatorMover.DoOpen: one key up (bGoStraight: straight to NextKeyNum).</summary>
        public override void DoOpen()
        {
            bOpening = true; bDelaying = false; LastKeyNum = KeyNum;
            if (!bGoStraight) InterpolateTo((byte)(KeyNum + 1), StepTime());
            else InterpolateTo((byte)NextKeyNum, (int)bKeepRotationDirection != 0 ? StepTime() : StepTime() * (NextKeyNum - KeyNum));
            AmbientSound = MoveAmbientSound;
        }

        /// <summary>ElevatorMover.DoClose: one key down (bGoStraight: straight to NextKeyNum).</summary>
        public override void DoClose()
        {
            bOpening = false; bDelaying = false; LastKeyNum = KeyNum;
            if (!bGoStraight) InterpolateTo((byte)(KeyNum - 1), StepTime());
            else InterpolateTo((byte)NextKeyNum, (int)bKeepRotationDirection != 0 ? StepTime() : StepTime() * (KeyNum - NextKeyNum));
            AmbientSound = MoveAmbientSound;
        }

        public partial class ElevatorTriggerGradual
        {
            public override void BeginState(Actor a) => ((ElevatorMover)a).bOpening = false;
            public virtual void KeyFrameReached(Mover self)
            {
                var m = (ElevatorMover)self;
                if (m.KeyNum < m.KeyEvent.Count) m.TriggerEvent(m.KeyEvent[m.KeyNum], m, null);
            }
            public virtual void InterpolateEnd(Mover self, Actor Other) { }

            // Labels: ChangeFrame 0; resume points ≥ 100.
            static readonly string[] _labels = { "ChangeFrame" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var m = (ElevatorMover)a;
                switch (pc)
                {
                    case 0:
                        m.bMoveKey = false;
                        if (m.MoveDirection > 0) m.DoOpen(); else m.DoClose();
                        m.FinishInterpolation();
                        return 100;
                    case 100:
                        if (m.MoveDirection > 0) m.FinishedClosing(); else m.FinishedOpening();
                        m.AmbientSound = ObjRef.None;
                        if (m.KeyNum != m.NextKeyNum) { m.GotoState("ElevatorTriggerGradual", "ChangeFrame"); return Stop; }
                        m.bMoveKey = true;
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class ElevatorTrigger
    {
        /// <summary>ElevatorTrigger.IsRelevant: by its own TriggerType (player / class / any / projectile; pawn: none).</summary>
        public virtual bool IsRelevant(Actor Other)
        {
            switch ((int)TriggerType)
            {
                case 0: return Other is Pawn p && p.IsPlayerPawn();
                case 2: return ClassProximityType != null && ClassProximityType.IsInstanceOfType(Other);
                case 3: return true;
                case 4: return Other is Projectile;
            }
            return false;
        }

        void MoveAll()
        {
            if (Event.IsNone) return;
            foreach (var em in AllActors<ElevatorMover>(Event)) em.MoveKeyframe(GotoKeyframe, MoveTime);
        }

        public override void Global_Touch(Actor Other)
        {
            if (!IsRelevant(Other)) return;
            MoveAll();
            if (bTriggerOnceOnly) SetCollision(false, bBlockActors, bBlockPlayers);
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => MoveAll();
    }
}
