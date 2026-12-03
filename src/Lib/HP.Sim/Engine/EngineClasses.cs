using System;

namespace HP.Sim.Engine
{
    /// <summary>Engine.Info: abstract base for informational actors.</summary>
    public partial class Info : Actor
    {
        public Info() { bHidden = true; }
    }

    /// <summary>Engine.ZoneInfo (ZoneInfo.uc): physics properties of a BSP zone. HP1 default gravity is -512.</summary>
    public partial class ZoneInfo : Info
    {
        public Name ZoneTag;
        public Vector ZoneGravity = new Vector(0f, 0f, -512f);
        public Vector ZoneVelocity;
        public float ZoneGroundFriction = 8f;
        public float ZoneFluidFriction = 1.2f;
        public float ZoneTerminalVelocity = 2500f;
        public Name ZonePlayerEvent;
        public int ZonePlayerCount;
        public int NumCarcasses;
        public int DamagePerSec;
        public Name DamageType;
        public int MaxCarcasses = 3;
        public ObjRef EntrySound, ExitSound;
        public bool bWaterZone, bFogZone, bKillZone, bNeutralZone, bGravityZone, bPainZone, bDestructive, bNoInventory;
        public bool bMoveProjectiles = true, bBounceVelocity;
        public byte AmbientBrightness, AmbientHue, AmbientSaturation = 255;

        public ZoneInfo() { bStatic = true; bNoDelete = true; bAlwaysRelevant = true; Texture = "Engine.S_ZoneInfo"; }

        /// <summary>ZoneInfo.Trigger: DamagePerSec != 0 → bPainZone.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) { if (DamagePerSec != 0) bPainZone = true; }

        /// <summary>event ActorEntered (ZoneInfo.uc:146).</summary>
        public virtual void ActorEntered(Actor Other)
        {
            if (bNoInventory && Other.IsA("Inventory") && Other.Owner == null) { Other.LifeSpan = 1.5f; return; }
            if (Other is Pawn p && p.bIsPlayer)
                if (++ZonePlayerCount == 1 && !ZonePlayerEvent.IsNone)
                    foreach (var a in XLevel.AllActors<Actor>(ZonePlayerEvent)) a.Trigger(this, p);
            if (bMoveProjectiles && ZoneVelocity != Vector.Zero)
            {
                if (Other.Physics == EPhysics.PHYS_Projectile) Other.Velocity += ZoneVelocity;
                else if (Other.IsA("Effects") && Other.Physics == EPhysics.PHYS_None)
                {
                    Other.SetPhysics(EPhysics.PHYS_Projectile);
                    Other.Velocity += ZoneVelocity;
                }
            }
        }

        /// <summary>event ActorLeaving (ZoneInfo.uc:173).</summary>
        public virtual void ActorLeaving(Actor Other)
        {
            if (Other is Pawn p && p.bIsPlayer)
                if (--ZonePlayerCount == 0 && !ZonePlayerEvent.IsNone)
                    foreach (var a in XLevel.AllActors<Actor>(ZonePlayerEvent)) a.UnTrigger(this, p);
        }
    }

    /// <summary>Engine.LevelInfo (LevelInfo.uc): the level's default zone and global state (actor 0).</summary>
    public partial class LevelInfo : ZoneInfo
    {
        public float TimeDilation = 1f;
        public float TimeSeconds;
        public string Title = "";
        public string Author = "";
        public string Pauser = "";
        public bool bLonePlayer, bBegunPlay, bPlayersOnly, bHighDetailMode, bDropDetail, bAggressiveLOD, bStartup;
        public float Brightness = 1f;
        public bool bCheckWalkSurfaces;
        // var(Audio) (LevelInfo.uc)
        public ObjRef Song;
        public byte SongSection;
        public byte CdTrack;
        public bool bDisableDefaultSong;
        // Level travel (LevelInfo.uc): set by ServerTravel, read by the host between ticks (UGameEngine::Tick travels when
        // NextURL is set and NextSwitchCountdown has run out).
        public string NextURL = "";
        public bool bNextItems;
        public float NextSwitchCountdown;
        public LevelInfo() { }

        /// <summary>
        /// Engine.LevelInfo.ServerTravel: the first request wins (NextURL empty); without a GameInfo (HP.Sim has none, and
        /// HP1 runs standalone, GameInfo.ProcessServerTravel: "switch immediately if not networking") the countdown is 0, so
        /// the host changes level after the current tick. The host clears NextURL when it has travelled.
        /// </summary>
        public virtual void ServerTravel(string URL, bool bItems)
        {
            if (string.IsNullOrEmpty(NextURL))
            {
                bNextItems = bItems;
                NextURL = URL ?? "";
                NextSwitchCountdown = 0f;
            }
        }
    }

    /// <summary>Engine.Brush: an actor with a brush model (CSG or moving).</summary>
    public partial class Brush : Actor
    {
        // var() ... (Brush.uc): the brush transform. TempScale is editor-only.
        public FScale MainScale = FScale.Identity;
        public FScale PostScale = FScale.Identity;

        // defaultproperties (work/hp1/defaults/Engine/Brush.txt)
        public Brush()
        {
            DrawType = EDrawType.DT_Brush; bStatic = true; bNoDelete = true; bHidden = true;
            CollideType = ECollideType.CT_Shape; bFixedRotationDir = true;
        }

        /// <summary>
        /// ABrush::ToWorld (Engine.dll!0x2a6f0): GMath.UnitCoords * Location * PostScale * Rotation * MainScale *
        /// -PrePivot — the coords that take the brush model's local space into the world.
        /// </summary>
        public Coords ToWorld() => ToWorldAt(Location, Rotation);

        /// <summary><see cref="ToWorld"/> for a test placement (encroachment checks at a destination).</summary>
        public Coords ToWorldAt(Vector location, Rotator rotation)
        {
            var c = CoordsOps.Translate(CoordsOps.Unit, location);
            c = CoordsOps.MulScale(c, PostScale);
            c = CoordsOps.Rotate(c, rotation);
            c = CoordsOps.MulScale(c, MainScale);
            return CoordsOps.Translate(c, -PrePivot);
        }
    }

    /// <summary>Engine.Decoration (fields the physics reads).</summary>
    public partial class Decoration : Actor
    {
        public bool bPushable;
        public bool bOnlyTriggerable;
        public bool bSplash;
        public bool bBobbing;
        public bool bWasCarried;

        /// <summary>
        /// Engine.Decoration.Destroyed: a carried decoration is dropped by its pawn base; the decoration's Event is
        /// triggered (instigator None) — e.g. Lev3_Dungeon's WiggentreeBark0 (Event GotWiggentreeBark → MusicEvent10,
        /// dun_ingredients). Not modelled: Contents/Content2/Content3 (no HP1 map sets them) and the push sound (KW
        /// decorations never start it).
        /// </summary>
        public override void Global_Destroyed()
        {
            if (Base is Pawn p && p.carriedDecoration == this) p.carriedDecoration = null;   // Pawn.DropDecoration: **uncertain**, HP1 never carries
            if (!Event.IsNone)
                foreach (var A in AllActors<Actor>(Event)) A.Trigger(this, null);
        }
    }

    /// <summary>Engine.Projectile: all variables (work/hp1/src/Engine/Projectile.uc) and its class defaults.</summary>
    public partial class Projectile : Actor
    {
        public float Speed;
        public float MaxSpeed = 2000f;
        public float Damage;
        public int MomentumTransfer;
        public Name MyDamageType;
        public ObjRef SpawnSound;
        public ObjRef ImpactSound;
        public ObjRef MiscSound;
        public float ExploWallOut;
        /// <summary>class&lt;Decal&gt;.</summary>
        public Type ExplosionDecal;

        /// <summary>Engine.Projectile.default (work/hp1/defaults/Engine/Projectile.txt; network-only flags omitted).</summary>
        public Projectile()
        {
            Physics = EPhysics.PHYS_Projectile;
            LifeSpan = 140f;
            bDirectional = true;
            DrawType = EDrawType.DT_Mesh;
            Texture = "Engine.S_Camera";
            bGameRelevant = true;
            SoundVolume = 0;
            CollisionRadius = 0f;
            CollisionHeight = 0f;
            bCollideActors = true;
            bCollideWorld = true;
        }

        /// <summary>Engine.Projectile.IsRelevantToMover: true (bProjTarget movers react to any projectile).</summary>
        public virtual bool IsRelevantToMover() => true;
    }

    /// <summary>Engine.Keypoint.</summary>
    public partial class Keypoint : Actor
    {
        public Keypoint() { bStatic = true; bHidden = true; }
    }

    /// <summary>Engine.NavigationPoint (UE1: navigation data not modelled; UE2: the PathList is
    /// <see cref="World.Ue2PathLists"/>, hp3content3).</summary>
    public partial class NavigationPoint : Actor
    {
        public NavigationPoint() { bStatic = true; bHidden = true; bCollideWhenPlacing = true; }

        /// <summary>Engine.NavigationPoint.ExtraCost (UE2): added to the cost of every path into this point.</summary>
        [Ue2] public int ExtraCost;
        /// <summary>Engine.NavigationPoint.bBlocked (UE2): no path search goes through this point.</summary>
        [Ue2] public bool bBlocked;
    }

    /// <summary>Engine.PlayerStart.</summary>
    public partial class PlayerStart : NavigationPoint
    {
        public byte TeamNumber;
        public bool bSinglePlayerStart = true, bCoopStart = true, bEnabled = true;
    }

    /// <summary>Engine.Triggers: abstract base of triggers.</summary>
    public partial class Triggers : Actor
    {
        public Triggers()
        {
            bHidden = true;
            bCollideActors = true;
            CollisionRadius = 40f;
            CollisionHeight = 40f;
        }
    }

    /// <summary>
    /// Engine.Trigger (HP1 work/hp1/src/Engine/Trigger.uc), ported by hand as the worked example of
    /// docs/specs/sim-core.md §8: one C# class per UnrealScript class, members named as in the original, every
    /// function cites Package.Class.Function, states as nested [State] classes.
    /// </summary>
    public partial class Trigger : Triggers
    {
        /// <summary>UE2 (HP3) appends TT_HumanPlayerProximity (= 5); UE1 values unchanged.</summary>
        public enum ETriggerType : byte { TT_PlayerProximity, TT_PawnProximity, TT_ClassProximity, TT_AnyProximity, TT_Shoot, TT_HumanPlayerProximity }

        // var() ... (Trigger.uc)
        public ETriggerType TriggerType;
        public string Message = "";
        public bool bTriggerOnceOnly;
        public bool bInitiallyActive = true;
        public Type ClassProximityType;
        public float RepeatTriggerTime;
        public float ReTriggerDelay;
        public float TriggerTime;
        public float DamageThreshold;
        public bool bTT_CP_EventMustMatchTag;
        public Actor TriggerActor;
        public Actor TriggerActor2;

        // defaultproperties (work/hp1/defaults/Engine/Trigger.txt)
        public Trigger()
        {
            InitialState = "NormalTrigger";
            Texture = "Engine.S_Trigger";
        }

        // Engine.Trigger.PostBeginPlay
        public override void Global_PostBeginPlay()
        {
            if (!bInitiallyActive) FindTriggerActor();
            if (TriggerType == ETriggerType.TT_Shoot)
            {
                bHidden = false;
                DrawType = EDrawType.DT_None;
                if (XLevel.IsUE2) bProjTarget = true;
            }
            // UE2 Engine.Trigger.PostBeginPlay: the initial state for Reset.
            bSavedInitialActive = bInitiallyActive;
            bSavedInitialCollision = bCollideActors;
            base.Global_PostBeginPlay();
        }

        // Engine.Trigger.FindTriggerActor
        public virtual void FindTriggerActor()
        {
            TriggerActor = null;
            TriggerActor2 = null;
            foreach (var A in AllActors<Actor>())
                if (A.Event == Tag)
                {
                    if (A.IsA("Counter")) return; // FIXME - handle counters (original comment)
                    if (TriggerActor == null) TriggerActor = A;
                    else { TriggerActor2 = A; return; }
                }
        }

        // Engine.Trigger.CheckTouchList
        public virtual void CheckTouchList()
        {
            for (int i = 0; i < 4; i++)
                if (Touching[i] != null) Touch(Touching[i]);
        }

        // Engine.Trigger.Activate
        public virtual void Activate(Actor Other, Pawn Instigator)
        {
            if (XLevel.IsUE2) { Ue2Activate(Other, Instigator); return; }
            if (!Event.IsNone)
                foreach (var A in AllActors<Actor>(Event)) A.Trigger(Other, Instigator);
            if (Other is Pawn p && p.SpecialGoal == this) p.SpecialGoal = null;
            // Message → Instigator.ClientMessage: presentation event
            if (Message != "" && Instigator != null) XLevel.Emit(new SimEvent(SimEventKind.Message, Instigator, Message));
        }

        // Engine.Trigger.Deactivate
        public virtual void Deactivate(Actor Other, Pawn Instigator)
        {
            if (!Event.IsNone)
                foreach (var A in AllActors<Actor>(Event)) A.UnTrigger(Other, Instigator);
        }

        // Engine.Trigger.IsRelevant
        public virtual bool IsRelevant(Actor Other)
        {
            if (!bInitiallyActive) return false;
            if (XLevel.IsUE2) return Ue2IsRelevant(Other);
            switch (TriggerType)
            {
                case ETriggerType.TT_PlayerProximity: return Other is Pawn p && p.bIsPlayer;
                case ETriggerType.TT_PawnProximity: return Other is Pawn; // Intelligence > BRAINS_None: **uncertain**, Intelligence not modelled
                case ETriggerType.TT_ClassProximity:
                    bool child = ClassProximityType != null && ClassProximityType.IsInstanceOfType(Other);
                    return bTT_CP_EventMustMatchTag ? (Other.Event == Tag && child) : child;
                case ETriggerType.TT_AnyProximity: return true;
                case ETriggerType.TT_Shoot: return Other is Projectile pr && pr.Damage >= DamageThreshold;
            }
            return false;
        }

        // Engine.Trigger.Touch
        public override void Global_Touch(Actor Other)
        {
            if (XLevel.IsUE2) { Ue2Touch(Other); return; }
            if (IsRelevant(Other))
            {
                if (ReTriggerDelay > 0f)
                {
                    if (Level.TimeSeconds - TriggerTime < ReTriggerDelay) return;
                    TriggerTime = Level.TimeSeconds;
                }
                Activate(Other, Other.Instigator);
                if (bTriggerOnceOnly) SetCollision(false, bBlockActors, bBlockPlayers);
                else if (RepeatTriggerTime > 0f) SetTimer(RepeatTriggerTime, false);
            }
        }

        // Engine.Trigger.Timer
        public override void Global_Timer()
        {
            bool bKeepTiming = false;
            for (int i = 0; i < 4; i++)
                if (Touching[i] != null && IsRelevant(Touching[i]))
                {
                    bKeepTiming = true;
                    Touch(Touching[i]);
                }
            if (bKeepTiming) SetTimer(RepeatTriggerTime, false);
        }

        // Engine.Trigger.TakeDamage
        public override void Global_TakeDamage(int Damage, Pawn instigatedBy, Vector hitlocation, Vector momentum, Name damageType)
        {
            if (bInitiallyActive && TriggerType == ETriggerType.TT_Shoot && Damage >= DamageThreshold && instigatedBy != null)
            {
                if (ReTriggerDelay > 0f)
                {
                    if (Level.TimeSeconds - TriggerTime < ReTriggerDelay) return;
                    TriggerTime = Level.TimeSeconds;
                }
                Activate(instigatedBy, instigatedBy);
                if (bTriggerOnceOnly) SetCollision(false, bBlockActors, bBlockPlayers);
            }
        }

        // Engine.Trigger.UnTouch
        public override void Global_UnTouch(Actor Other)
        {
            if (XLevel.IsUE2) { Ue2UnTouch(Other); return; }
            if (IsRelevant(Other)) Deactivate(Other, Other.Instigator);
        }

        // Engine.Trigger state() NormalTrigger { } (UE1/HP1). KW v79 (HP2 Engine.u Trigger.NormalTrigger.Trigger): a trigger
        // triggered by another actor (a cut scene's "Trigger X", a Dispatcher, ...) runs GlobalTriggerHandler (H2.8).
        [State]
        public class NormalTrigger : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                if (a.XLevel != null && a.XLevel.IsKwV79) ((Trigger)a).GlobalTriggerHandler(Other, EventInstigator);
                else base.Trigger(a, Other, EventInstigator);
            }
        }

        /// <summary>
        /// KW v79 Engine.Trigger.GlobalTriggerHandler (HP2 Engine.u): an active trigger with bDoActionWhenTriggered acts as
        /// if touched (Activate; once only → no more collision, else the repeat timer); with bSendEventOnEvent it sends its
        /// Event (TriggerEvent, which a subclass may override: HarryToGoyleTrigger).
        /// </summary>
        public virtual void GlobalTriggerHandler(Actor Other, Pawn EventInstigator)
        {
            if (!bInitiallyActive) return;
            if (bDoActionWhenTriggered)
            {
                Activate(Other, EventInstigator);
                if (bTriggerOnceOnly) SetCollision(false, bBlockActors, bBlockPlayers);
                else if (RepeatTriggerTime > 0f) SetTimer(RepeatTriggerTime, false);
            }
            else if (bSendEventOnEvent) TriggerEvent(Event, this, EventInstigator);
        }

        // Engine.Trigger state() OtherTriggerToggles
        [State]
        public class OtherTriggerToggles : ActorState
        {
            // Engine.Trigger.OtherTriggerToggles.Trigger
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Trigger)a;
                self.bInitiallyActive = !self.bInitiallyActive;
                if (self.bInitiallyActive) self.CheckTouchList();
            }
        }

        // Engine.Trigger state() OtherTriggerTurnsOn
        [State]
        public class OtherTriggerTurnsOn : ActorState
        {
            // Engine.Trigger.OtherTriggerTurnsOn.Trigger
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Trigger)a;
                bool bWasActive = self.bInitiallyActive;
                self.bInitiallyActive = true;
                if (!bWasActive) self.CheckTouchList();
            }
        }

        // Engine.Trigger state() OtherTriggerTurnsOff
        [State]
        public class OtherTriggerTurnsOff : ActorState
        {
            // Engine.Trigger.OtherTriggerTurnsOff.Trigger
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => ((Trigger)a).bInitiallyActive = false;
        }

        // Engine.Trigger state() OtherTriggerDetermines (UE2)
        [State, Ue2]
        public class OtherTriggerDetermines : ActorState
        {
            // Engine.Trigger.OtherTriggerDetermines.Trigger
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Trigger)a;
                if (Other is Trigger t)
                {
                    if (t.TellOtherTrigger == ETellOtherTrigger.TOT_TurnOn) { self.bInitiallyActive = true; self.CheckTouchList(); }
                    else if (t.TellOtherTrigger == ETellOtherTrigger.TOT_TurnOff) self.bInitiallyActive = false;
                }
                else self.Global_Trigger(Other, EventInstigator);
            }
        }
    }
}
