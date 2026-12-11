using System;

namespace HP.Sim.Engine
{
    /// <summary>
    /// Engine.Mover (HP1 work/hp1/src/Engine/Mover.uc, KW build) with the native AActor::physMovingBrush
    /// (Engine.dll!0x105ed0). Keyframe interpolation, the trigger/bump/stand states with their state code, sounds,
    /// slaves/attachments, return groups and encroachment reactions. Not ported: the AI door handling (HandleDoor,
    /// HandleTriggerDoor, SpecialHandling — only the unported native path finding calls them) and the network
    /// client smoothing (Timer only keeps RealPosition/RealRotation as in standalone).
    /// docs/specs/ue1-physics.md §11.
    /// </summary>
    public partial class Mover : Brush
    {
        public enum EMoverEncroachType : byte { ME_StopWhenEncroach, ME_ReturnWhenEncroach, ME_CrushWhenEncroach, ME_IgnoreWhenEncroach }
        public enum EMoverGlideType : byte { MV_MoveByTime, MV_GlideByTime }
        public enum EBumpType : byte { BT_PlayerBump, BT_PawnBump, BT_AnyBump }

        // var() ... (Mover.uc, declaration order)
        public EMoverEncroachType MoverEncroachType = EMoverEncroachType.ME_ReturnWhenEncroach;
        public EMoverGlideType MoverGlideType = EMoverGlideType.MV_GlideByTime;
        public EBumpType BumpType;
        public byte KeyNum;
        public byte PrevKeyNum;
        public byte NumKeys = 2;
        public byte WorldRaytraceKey;
        public byte BrushRaytraceKey;
        public float MoveTime = 1f;
        public float StayOpenTime = 4f;
        public float OtherTime;
        public int EncroachDamage;
        public bool bTriggerOnceOnly;
        public bool bSlave;
        public bool bUseTriggered;
        public bool bDamageTriggered;
        public bool bDynamicLightMover;
        public Name PlayerBumpEvent;
        public Name BumpEvent;
        public Actor SavedTrigger;
        public float DamageThreshold;
        public int numTriggerEvents;
        public Mover Leader;
        public Mover Follower;
        public Name ReturnGroup;
        public float DelayTime;
        // Mover.uc redeclares AttachTag; Actor.AttachTag is used (same name, same meaning).
        public ObjRef OpeningSound, OpenedSound, ClosingSound, ClosedSound, MoveAmbientSound, FailSound;
        public Vector[] KeyPos = new Vector[8];
        public Rotator[] KeyRot = new Rotator[8];
        public Vector BasePos, OldPos, OldPrePivot, SavedPos;
        public Rotator BaseRot, OldRot, SavedRot;
        /// <summary>Mover's own interpolation alpha (Mover.uc redeclares Actor.PhysAlpha/PhysRate; Mover+0x428/+0x42c).</summary>
        public new float PhysAlpha;
        public new float PhysRate;
        public NavigationPoint myMarker;
        public Actor TriggerActor;
        public Actor TriggerActor2;
        public Pawn WaitingPawn;
        public bool bOpening, bDelaying, bClientPause;
        public bool bPlayerOnly;
        public HP.Sim.Engine.Trigger RecommendedTrigger;
        public Vector SimOldPos;
        public int SimOldRotPitch, SimOldRotYaw, SimOldRotRoll;
        public Vector SimInterpolate;
        public Vector RealPosition;
        public Rotator RealRotation;
        public int ClientUpdate;

        // defaultproperties (work/hp1/defaults/Engine/Mover.txt)
        public Mover()
        {
            bStatic = false;
            bHidden = false;
            bIsMover = true;
            bAlwaysRelevant = true;
            Physics = EPhysics.PHYS_MovingBrush;
            RemoteRole = ENetRole.ROLE_SimulatedProxy;
            InitialState = "BumpOpenTimed";
            SoundVolume = 228;
            TransientSoundVolume = 3f;
            CollisionRadius = 160f;
            CollisionHeight = 160f;
            bCollideActors = true;
            bBlockActors = true;
            bBlockPlayers = true;
            CollideType = ECollideType.CT_Shape;
        }

        // ------------------------------------------------------------------------------------------------
        // Native physics

        /// <summary>
        /// AActor::physMovingBrush (Engine.dll!0x105ed0, HP1 build). While bInterpolating: KW falling movers
        /// (bCollideWorld) first fall with the zone gravity and carry their keyframe along; then the alpha advances by
        /// PhysRate·dt (the time beyond the keyframe is kept for the next pass), MV_GlideByTime smooths it (3a²−2a³), and
        /// the brush moves to OldPos + (BasePos+KeyPos[KeyNum] − OldPos)·a with rotation OldRot + round(Δ·a). The
        /// alpha only advances by the fraction actually moved; a blocked move stops the interpolation (bInterpolating
        /// = false without KeyFrameReached — unlike stock UE1), a completed one calls KeyFrameReached.
        /// hp3content12 (H3.21): HP3's AMover::physMovingBrush (UE2 Engine.dll!0x104da1f0) has no falling pass — a
        /// UE2 mover never falls with the zone gravity, whatever its bCollideWorld (HP3_Adv5Shack's room G blocks are
        /// static-mesh ElevatorMovers with bCollideWorld that slide on the floor; with the KW fall they dropped
        /// through it). The KW fall stays for HP1/HP2.
        /// </summary>
        protected override void physMovingBrush(float DeltaTime)
        {
            int k = KeyNum;
            if (k > 7) k = 7; // decompile clamps to 8 (one past KeyPos); KeyNum is always clamped to 0..7 by script
            while (bInterpolating && 0f < DeltaTime)
            {
                bool fell = false;
                if (bCollideWorld && Region.Zone != null && XLevel?.IsUE2 != true)
                {
                    // KW: a world-colliding mover falls (velocity projected on the gravity + ½·g·dt²).
                    var g = Region.Zone.ZoneGravity;
                    double gv = (double)g.X * Velocity.X + (double)g.Y * Velocity.Y + (double)g.Z * Velocity.Z;
                    double inv = 1.0 / ((double)g.Z * g.Z + (double)g.Y * g.Y + (double)g.X * g.X);
                    float half = (float)((double)DeltaTime * DeltaTime * 0.5);
                    var disp = new Vector(
                        (float)(inv * gv * g.X * DeltaTime) + half * g.X,
                        (float)(inv * gv * g.Y * DeltaTime) + half * g.Y,
                        (float)(inv * gv * g.Z * DeltaTime) + half * g.Z);
                    Velocity = new Vector(DeltaTime * g.X + Velocity.X, DeltaTime * g.Y + Velocity.Y, DeltaTime * g.Z + Velocity.Z);
                    var start = Location;
                    XLevel.MoveActor(this, disp, Rotation, out var fh);
                    if (fh.Time <= 0f) FindBase();
                    else
                    {
                        var moved = Location - start;
                        KeyPos[k] = moved + KeyPos[k];
                        OldPos = moved + OldPos;
                        fell = true;
                    }
                }

                float alpha = (float)((double)DeltaTime * PhysRate + PhysAlpha);
                if (alpha <= 1f) DeltaTime = 0f;
                else if (1f <= PhysAlpha) { DeltaTime = 0f; alpha = 1f; }
                else
                {
                    float over = alpha - 1f, span = alpha - PhysAlpha;
                    alpha = 1f;
                    DeltaTime = (over / span) * DeltaTime;
                }
                float render = MoverGlideType == EMoverGlideType.MV_GlideByTime
                    ? (float)((double)alpha * alpha * 3.0 - ((double)alpha * alpha * alpha * 2.0))
                    : alpha;

                // Rotation: OldRot + round((BaseRot + KeyRot[k] − OldRot) · render); pitch goes through a float store.
                var target = KeyRot[k] + BaseRot;
                var d = target - OldRot;
                int rp = UMath.Round((float)((double)(float)d.Pitch * render));
                int ry = RoundD((double)(float)d.Yaw * render);
                int rr = RoundD((double)(float)d.Roll * render);
                var newRot = new Rotator(OldRot.Pitch + rp, OldRot.Yaw + ry, OldRot.Roll + rr);
                var dest = KeyPos[k] + BasePos;
                var delta = OldPos + (dest - OldPos) * render - Location;

                bool ok = XLevel.MoveActor(this, delta, newRot, out var hit);
                if (ok) PhysAlpha = (alpha - PhysAlpha) * hit.Time + PhysAlpha;
                if (!fell)
                {
                    if (1f <= hit.Time)
                    {
                        if (1f <= PhysAlpha)
                        {
                            bInterpolating = false;
                            KeyFrameReached();
                        }
                    }
                    else bInterpolating = false;
                }
            }
        }

        static int RoundD(double x) => (int)Math.Round(x, MidpointRounding.ToEven);

        // ------------------------------------------------------------------------------------------------
        // Functions (Mover.uc)

        // Engine.Mover.Timer (standalone branch: remember the real position when at rest)
        public override void Global_Timer()
        {
            if (Velocity != Vector.Zero) { bClientPause = false; return; }
            RealPosition = Location;
            RealRotation = Rotation;
        }

        // Engine.Mover.FindTriggerActor
        public virtual void FindTriggerActor()
        {
            TriggerActor = null;
            TriggerActor2 = null;
            foreach (var A in AllActors<Actor>())
                if (A.Event == Tag && (A.IsA("Trigger") || A.IsA("Mover")))
                {
                    if (A.IsA("Counter") || A.IsA("Pawn"))
                    {
                        bPlayerOnly = true;
                        return;
                    }
                    if (TriggerActor == null) TriggerActor = A;
                    else if (TriggerActor2 == null) TriggerActor2 = A;
                }
            if (TriggerActor == null)
            {
                bPlayerOnly = BumpType == EBumpType.BT_PlayerBump;
                return;
            }
            bPlayerOnly = TriggerActor is HP.Sim.Engine.Trigger t1 && t1.TriggerType == HP.Sim.Engine.Trigger.ETriggerType.TT_PlayerProximity;
            if (bPlayerOnly && TriggerActor2 != null)
            {
                // The original tests TriggerActor's type again here (as written in Mover.uc).
                bPlayerOnly = TriggerActor2 is HP.Sim.Engine.Trigger && ((HP.Sim.Engine.Trigger)TriggerActor).TriggerType == HP.Sim.Engine.Trigger.ETriggerType.TT_PlayerProximity;
                if (!bPlayerOnly)
                {
                    var A = TriggerActor;
                    TriggerActor = TriggerActor2;
                    TriggerActor2 = A;
                }
            }
        }

        // Engine.Mover.InterpolateTo
        public void InterpolateTo(byte NewKeyNum, float Seconds)
        {
            NewKeyNum = (byte)Math.Min((int)NewKeyNum, KeyPos.Length - 1);
            if (NewKeyNum == PrevKeyNum && KeyNum != PrevKeyNum)
            {
                // Reverse the movement smoothly.
                PhysAlpha = 1f - PhysAlpha;
                OldPos = BasePos + KeyPos[KeyNum];
                OldRot = BaseRot + KeyRot[KeyNum];
            }
            else
            {
                OldPos = Location;
                OldRot = Rotation;
                PhysAlpha = 0f;
            }
            SetPhysics(EPhysics.PHYS_MovingBrush);
            bInterpolating = true;
            PrevKeyNum = KeyNum;
            KeyNum = NewKeyNum;
            PhysRate = 1f / UMath.FMax(Seconds, 0.005f);

            ClientUpdate++;
            SimOldPos = OldPos;
            SimOldRotYaw = OldRot.Yaw;
            SimOldRotPitch = OldRot.Pitch;
            SimOldRotRoll = OldRot.Roll;
            SimInterpolate.X = 100f * PhysAlpha;
            SimInterpolate.Y = 100f * UMath.FMax(0.01f, PhysRate);
            SimInterpolate.Z = 256 * PrevKeyNum + KeyNum;
        }

        // Engine.Mover.SetKeyframe
        public void SetKeyframe(byte NewKeyNum, Vector NewLocation, Rotator NewRotation)
        {
            KeyNum = (byte)Math.Min((int)NewKeyNum, KeyPos.Length - 1);
            KeyPos[KeyNum] = NewLocation;
            KeyRot[KeyNum] = NewRotation;
        }

        /// <summary>event KeyFrameReached (AMover::eventKeyFrameReached, called by physMovingBrush).</summary>
        public virtual void KeyFrameReached() => InterpolateEnd(this);

        // KW v79 and UE2 movers can give each key its own duration.
        float MoveTimeForKey(int key)
        {
            int keyCount = XLevel?.IsUE2 == true ? 24 : XLevel?.IsKwV79 == true ? 8 : 0;
            if (key < keyCount && MoveTimes != null && key < MoveTimes.Length && MoveTimes[key] > 0f)
                return MoveTimes[key];
            return MoveTime;
        }

        // Engine.Mover.InterpolateEnd
        public virtual void InterpolateEnd(Actor Other)
        {
            byte OldKeyNum = PrevKeyNum;
            PrevKeyNum = KeyNum;
            PhysAlpha = 0f;
            ClientUpdate--;
            if (KeyNum > 0 && KeyNum < OldKeyNum)
                InterpolateTo((byte)(KeyNum - 1), MoveTimeForKey(KeyNum - 1));
            else if (KeyNum < NumKeys - 1 && KeyNum > OldKeyNum)
                InterpolateTo((byte)(KeyNum + 1), MoveTimeForKey(KeyNum));
            else
            {
                AmbientSound = ObjRef.None;
                if (ClientUpdate == 0)
                {
                    RealPosition = Location;
                    RealRotation = Rotation;
                }
            }
        }

        // Engine.Mover.InstantReset
        public void InstantReset()
        {
            bool bSaveCollide = bCollideWorld;
            bCollideWorld = false;
            OldPos = BasePos;
            SetLocation(BasePos);
            bCollideWorld = bSaveCollide;
        }

        // Engine.Mover.FinishNotify (Level.PawnList walked as World.PawnList)
        public virtual void FinishNotify()
        {
            if (StandingCount > 0)
                foreach (var P in XLevel.PawnList())
                    if (P.Base == this)
                    {
                        P.StopWaiting();
                        if (P.SpecialGoal == this || (P.SpecialGoal == myMarker && myMarker != null)) P.SpecialGoal = null;
                        if (P == WaitingPawn) WaitingPawn = null;
                    }
            if (WaitingPawn != null)
            {
                WaitingPawn.StopWaiting();
                if (WaitingPawn.SpecialGoal == this || (WaitingPawn.SpecialGoal == myMarker && myMarker != null)) WaitingPawn.SpecialGoal = null;
                WaitingPawn = null;
            }
        }

        // Engine.Mover.FinishedClosing
        public virtual void FinishedClosing()
        {
            PlaySound(ClosedSound, SoundSlot.None);
            if (SavedTrigger != null) SavedTrigger.EndEvent();
            SavedTrigger = null;
            Instigator = null;
            FinishNotify();
        }

        // Engine.Mover.FinishedOpening
        public virtual void FinishedOpening()
        {
            if (Location == OldPos) PlaySound(FailSound, SoundSlot.None); // did not move
            else PlaySound(OpenedSound, SoundSlot.None);
            if (!Event.IsNone)
                foreach (var A in AllActors<Actor>(Event)) A.Trigger(this, Instigator);
            FinishNotify();
        }

        // Engine.Mover.DoOpen
        public virtual void DoOpen()
        {
            bOpening = true;
            bDelaying = false;
            InterpolateTo(1, MoveTimeForKey(0));
            PlaySound(OpeningSound, SoundSlot.None);
            AmbientSound = MoveAmbientSound;
        }

        // Engine.Mover.DoClose
        public virtual void DoClose()
        {
            bOpening = false;
            bDelaying = false;
            InterpolateTo((byte)Math.Max(0, KeyNum - 1), MoveTimeForKey(KeyNum));
            PlaySound(ClosingSound, SoundSlot.None);
            if (!Event.IsNone)
                foreach (var A in AllActors<Actor>(Event)) A.UnTrigger(this, Instigator);
            AmbientSound = MoveAmbientSound;
        }

        // Engine.Mover.BeginPlay (standalone)
        public override void Global_BeginPlay()
        {
            RealPosition = Location;
            RealRotation = Rotation;
            base.Global_BeginPlay();
            KeyNum = (byte)Math.Min((int)KeyNum, KeyPos.Length - 1);
            PhysAlpha = 0f;
            Move(BasePos + KeyPos[KeyNum] - Location);
            SetRotation(BaseRot + KeyRot[KeyNum]);
            if (ReturnGroup.IsNone) ReturnGroup = Tag;
        }

        /// <summary>
        /// Engine.Mover.PostBeginPlay. Level.Game.IsRelevant(self) is taken as true (no GameInfo is modelled; HP1's
        /// Engine.GameInfo keeps every actor in single player apart from OddsOfAppearing, which is 1 for all movers).
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            FindTriggerActor();
            if (!AttachTag.IsNone)
            {
                foreach (var Act in AllActors<Actor>(AttachTag))
                {
                    if (!(Act is Mover M)) Act.SetBase(this);
                    else if (M.bSlave)
                    {
                        M.GotoState(Name.None);
                        M.SetBase(this);
                    }
                }
            }
            else if (!bSlave)
            {
                foreach (var M in AllActors<Mover>(Tag))
                    if (M.bSlave)
                    {
                        M.GotoState(Name.None);
                        M.SetBase(this);
                    }
            }
            if (Leader == null)
            {
                Leader = this;
                foreach (var M in AllActors<Mover>())
                    if (M != this && M.ReturnGroup == ReturnGroup)
                    {
                        M.Leader = this;
                        M.Follower = Follower;
                        Follower = M;
                    }
            }
            // @PAB (KW): projectile-target movers are Flipendo targets.
            if (bProjTarget) eVulnerableToSpell = ESpellType.SPELL_Flipendo;
        }

        // Engine.Mover.MakeGroupStop
        public void MakeGroupStop()
        {
            bInterpolating = false;
            AmbientSound = ObjRef.None;
            GotoLabel(Name.None); // GotoState( , '' ): stay in the state, stop its code
            Follower?.MakeGroupStop();
        }

        // Engine.Mover.MakeGroupReturn
        public void MakeGroupReturn()
        {
            bInterpolating = false;
            AmbientSound = ObjRef.None;
            if (KeyNum < PrevKeyNum) GotoState(GetStateName(), "Open");
            else GotoState(GetStateName(), "Close");
            Follower?.MakeGroupReturn();
        }

        // Engine.Mover.EncroachingOn
        public override bool Global_EncroachingOn(Actor Other)
        {
            if (Other.IsA("Carcass") || Other.IsA("Decoration"))
            {
                Other.TakeDamage(10000, null, Other.Location, Vector.Zero, "Crushed");
                return false;
            }
            if (Other.IsA("Fragment") || (Other.IsA("Inventory") && Other.Owner == null))
            {
                Other.Destroy();
                return false;
            }
            if (EncroachDamage != 0) Other.TakeDamage(EncroachDamage, Instigator, Other.Location, Vector.Zero, "Crushed");
            if (Other is Pawn P && P.bIsPlayer)
            {
                if (!PlayerBumpEvent.IsNone) Bump(Other);
                // myMarker / UnderLift: AI only (navigation not ported; myMarker is never set).
            }
            // HP2's Mover.uc treats the "Really" kinds (4..7: ME_ReallyStopWhenEncroach, ME_ReallyReturnWhenEncroach,
            // ME_ReallyCrushWhenEncroach, ME_ReallyIgnoreWhenEncroach) here as their plain counterparts.
            var kind = (byte)MoverEncroachType is >= 4 and <= 7 ? (EMoverEncroachType)((byte)MoverEncroachType - 4) : MoverEncroachType;
            switch (kind)
            {
                case EMoverEncroachType.ME_StopWhenEncroach:
                    (Leader ?? this).MakeGroupStop();
                    return true;
                case EMoverEncroachType.ME_ReturnWhenEncroach:
                    (Leader ?? this).MakeGroupReturn();
                    if (Other is Pawn op)
                    {
                        if (op.bIsPlayer) op.PlaySound(op.Land, SoundSlot.Talk);
                        else op.PlaySound(op.HitSound1, SoundSlot.Talk);
                    }
                    return true;
                case EMoverEncroachType.ME_CrushWhenEncroach:
                    Other.KilledBy(Instigator);
                    return false;
                default:
                    return false;
            }
        }

        // Engine.Mover.IsRelevant
        public virtual bool IsRelevant(Actor Other)
        {
            if (bProjTarget) return Other is Projectile pr && pr.IsRelevantToMover();
            if (BumpType == EBumpType.BT_PawnBump) return Other.bIsPawn && Other.Mass >= 10f;
            if (BumpType == EBumpType.BT_PlayerBump) return Other is PlayerPawn;
            return true;
        }

        // Engine.Mover.Bump
        public override void Global_Bump(Actor Other)
        {
            if (!IsRelevant(Other)) return;
            var P = Other as PlayerPawn;
            if (!BumpEvent.IsNone)
                foreach (var A in AllActors<Actor>(BumpEvent)) A.Trigger(this, P);
            if (P != null)
            {
                if (P.bIsPlayer && !PlayerBumpEvent.IsNone)
                    foreach (var A in AllActors<Actor>(PlayerBumpEvent)) A.Trigger(this, P);
                if (P.SpecialGoal == this) P.SpecialGoal = null;
            }
        }

        // Engine.Mover.TakeDamage
        public override void Global_TakeDamage(int Damage, Pawn instigatedBy, Vector hitlocation, Vector momentum, Name damageType)
        {
            if (bDamageTriggered && Damage >= DamageThreshold) Trigger(this, instigatedBy);
        }

        // ------------------------------------------------------------------------------------------------
        // States. State code: labels at pc = index; resume points >= 100. A statement that can change this mover's
        // state (it triggers other actors, which may trigger back) ends its case so ProcessState sees the jump.

        // Engine.Mover state() TriggerOpenTimed
        [State]
        public class TriggerOpenTimed : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Mover)a;
                self.SavedTrigger = Other;
                self.Instigator = EventInstigator;
                if (self.SavedTrigger != null) self.SavedTrigger.BeginEvent();
                self.GotoState("TriggerOpenTimed", "Open");
            }
            public override void BeginState(Actor a) => ((Mover)a).bOpening = false;

            static readonly string[] _labels = { "Open", "Close" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Mover)a;
                switch (pc)
                {
                    case 0: // Open:
                        self.Disable("Trigger");
                        if (self.DelayTime > 0f) { self.bDelaying = true; self.Sleep(self.DelayTime); return 100; }
                        goto case 100;
                    case 100: self.DoOpen(); self.FinishInterpolation(); return 101;
                    case 101: self.FinishedOpening(); return 102;
                    case 102: self.Sleep(self.StayOpenTime); return 103;
                    case 103:
                        if (self.bTriggerOnceOnly) { self.GotoState(Name.None); return Stop; }
                        goto case 1;
                    case 1: // Close:
                        self.DoClose(); return 104;
                    case 104: self.FinishInterpolation(); return 105;
                    case 105: self.FinishedClosing(); return 106;
                    case 106: self.Enable("Trigger"); return Stop;
                }
                return Stop;
            }
        }

        // Engine.Mover state() TriggerToggle
        [State]
        public class TriggerToggle : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Mover)a;
                self.SavedTrigger = Other;
                self.Instigator = EventInstigator;
                if (self.SavedTrigger != null) self.SavedTrigger.BeginEvent();
                if (self.KeyNum == 0 || self.KeyNum < self.PrevKeyNum) self.GotoState("TriggerToggle", "Open");
                else self.GotoState("TriggerToggle", "Close");
            }

            static readonly string[] _labels = { "Open", "Close" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Mover)a;
                switch (pc)
                {
                    case 0: // Open:
                        if (self.DelayTime > 0f) { self.bDelaying = true; self.Sleep(self.DelayTime); return 100; }
                        goto case 100;
                    case 100: self.DoOpen(); self.FinishInterpolation(); return 101;
                    case 101: self.FinishedOpening(); return 102;
                    case 102: if (self.SavedTrigger != null) self.SavedTrigger.EndEvent(); return Stop;
                    case 1: // Close:
                        self.DoClose(); return 103;
                    case 103: self.FinishInterpolation(); return 104;
                    case 104: self.FinishedClosing(); return Stop;
                }
                return Stop;
            }
        }

        // Engine.Mover state() TriggerControl
        [State]
        public class TriggerControl : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Mover)a;
                self.numTriggerEvents++;
                self.SavedTrigger = Other;
                self.Instigator = EventInstigator;
                if (self.SavedTrigger != null) self.SavedTrigger.BeginEvent();
                self.GotoState("TriggerControl", "Open");
            }
            public override void UnTrigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Mover)a;
                self.numTriggerEvents--;
                if (self.numTriggerEvents <= 0)
                {
                    self.numTriggerEvents = 0;
                    self.SavedTrigger = Other;
                    self.Instigator = EventInstigator;
                    self.SavedTrigger?.BeginEvent();
                    self.GotoState("TriggerControl", "Close");
                }
            }
            public override void BeginState(Actor a) => ((Mover)a).numTriggerEvents = 0;

            static readonly string[] _labels = { "Open", "Close" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Mover)a;
                switch (pc)
                {
                    case 0: // Open:
                        if (self.DelayTime > 0f) { self.bDelaying = true; self.Sleep(self.DelayTime); return 100; }
                        goto case 100;
                    case 100: self.DoOpen(); self.FinishInterpolation(); return 101;
                    case 101: self.FinishedOpening(); return 102;
                    case 102: self.SavedTrigger?.EndEvent(); return 103; // None = script "Accessed None" (no-op)
                    case 103:
                        if (self.bTriggerOnceOnly) { self.GotoState(Name.None); return Stop; }
                        return Stop;
                    case 1: // Close:
                        self.DoClose(); return 104;
                    case 104: self.FinishInterpolation(); return 105;
                    case 105: self.FinishedClosing(); return Stop;
                }
                return Stop;
            }
        }

        // Engine.Mover state() TriggerPound
        [State]
        public class TriggerPound : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Mover)a;
                self.numTriggerEvents++;
                self.SavedTrigger = Other;
                self.Instigator = EventInstigator;
                self.GotoState("TriggerPound", "Open");
            }
            public override void UnTrigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Mover)a;
                self.numTriggerEvents--;
                if (self.numTriggerEvents <= 0)
                {
                    self.numTriggerEvents = 0;
                    self.SavedTrigger = null;
                    self.Instigator = null;
                    self.GotoState("TriggerPound", "Close");
                }
            }
            public override void BeginState(Actor a) => ((Mover)a).numTriggerEvents = 0;

            static readonly string[] _labels = { "Open", "Close" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Mover)a;
                switch (pc)
                {
                    case 0: // Open:
                        if (self.DelayTime > 0f) { self.bDelaying = true; self.Sleep(self.DelayTime); return 100; }
                        goto case 100;
                    case 100: self.DoOpen(); self.FinishInterpolation(); return 101;
                    case 101: self.Sleep(self.OtherTime); return 1;
                    case 1: // Close:
                        self.DoClose(); return 102;
                    case 102: self.FinishInterpolation(); return 103;
                    case 103: self.Sleep(self.StayOpenTime); return 104;
                    case 104:
                        if (self.bTriggerOnceOnly) { self.GotoState(Name.None); return Stop; }
                        if (self.SavedTrigger != null) goto case 0;
                        return Stop;
                }
                return Stop;
            }
        }

        // Engine.Mover state() BumpOpenTimed
        [State]
        public class BumpOpenTimed : ActorState
        {
            public override void Bump(Actor a, Actor Other)
            {
                var self = (Mover)a;
                if (!self.IsRelevant(Other)) return;
                self.Global_Bump(Other);
                self.SavedTrigger = null;
                self.Instigator = Other as Pawn;
                self.GotoState("BumpOpenTimed", "Open");
            }

            static readonly string[] _labels = { "Open", "Close" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Mover)a;
                switch (pc)
                {
                    case 0: // Open:
                        self.Disable("Bump");
                        if (self.DelayTime > 0f) { self.bDelaying = true; self.Sleep(self.DelayTime); return 100; }
                        goto case 100;
                    case 100: self.DoOpen(); self.FinishInterpolation(); return 101;
                    case 101: self.FinishedOpening(); return 102;
                    case 102: self.Sleep(self.StayOpenTime); return 103;
                    case 103:
                        if (self.bTriggerOnceOnly) { self.GotoState(Name.None); return Stop; }
                        goto case 1;
                    case 1: // Close:
                        self.DoClose(); return 104;
                    case 104: self.FinishInterpolation(); return 105;
                    case 105: self.FinishedClosing(); return 106;
                    case 106: self.Enable("Bump"); return Stop;
                }
                return Stop;
            }
        }

        // Engine.Mover state() BumpButton
        [State]
        public class BumpButton : ActorState
        {
            public override void Bump(Actor a, Actor Other)
            {
                var self = (Mover)a;
                if (!self.IsRelevant(Other)) return;
                self.Global_Bump(Other);
                self.SavedTrigger = Other;
                self.Instigator = Other as Pawn;
                self.GotoState("BumpButton", "Open");
            }
            public override void BeginEvent(Actor a) => ((Mover)a).bSlave = true;
            public override void EndEvent(Actor a)
            {
                var self = (Mover)a;
                self.bSlave = false;
                self.Instigator = null;
                self.GotoState("BumpButton", "Close");
            }

            static readonly string[] _labels = { "Open", "Close" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Mover)a;
                switch (pc)
                {
                    case 0: // Open:
                        self.Disable("Bump");
                        if (self.DelayTime > 0f) { self.bDelaying = true; self.Sleep(self.DelayTime); return 100; }
                        goto case 100;
                    case 100: self.DoOpen(); self.FinishInterpolation(); return 101;
                    case 101: self.FinishedOpening(); return 102;
                    case 102:
                        if (self.bTriggerOnceOnly) { self.GotoState(Name.None); return Stop; }
                        if (self.bSlave) return Stop;
                        goto case 1;
                    case 1: // Close:
                        self.DoClose(); return 103;
                    case 103: self.FinishInterpolation(); return 104;
                    case 104: self.FinishedClosing(); return 105;
                    case 105: self.Enable("Bump"); return Stop;
                }
                return Stop;
            }
        }

        // Engine.Mover state() StandOpenTimed
        [State]
        public class StandOpenTimed : ActorState
        {
            public override void Attach(Actor a, Actor Other)
            {
                var self = (Mover)a;
                if (!self.IsRelevant(Other)) return;
                self.SavedTrigger = null;
                self.GotoState("StandOpenTimed", "Open");
            }

            static readonly string[] _labels = { "Open", "Close" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Mover)a;
                switch (pc)
                {
                    case 0: // Open:
                        self.Disable("Attach");
                        if (self.DelayTime > 0f) { self.bDelaying = true; self.Sleep(self.DelayTime); return 100; }
                        goto case 100;
                    case 100: self.DoOpen(); self.FinishInterpolation(); return 101;
                    case 101: self.FinishedOpening(); return 102;
                    case 102: self.Sleep(self.StayOpenTime); return 103;
                    case 103:
                        if (self.bTriggerOnceOnly) { self.GotoState(Name.None); return Stop; }
                        goto case 1;
                    case 1: // Close:
                        self.DoClose(); return 104;
                    case 104: self.FinishInterpolation(); return 105;
                    case 105: self.FinishedClosing(); return 106;
                    case 106: self.Enable("Attach"); return Stop;
                }
                return Stop;
            }
        }
    }
}
