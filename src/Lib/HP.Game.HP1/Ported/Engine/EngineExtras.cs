using System;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP1.Engine
{
    /// <summary>
    /// Hand port of Engine.GridMover (work/hp1/src/Engine/GridMover.uc): a mover pushed one MoveIncrement along the
    /// grid axis it is bumped on (away from the bumper) — Lev_Tut3's Flipendo blocks (bProjTarget: only spells that
    /// IsRelevantToMover, i.e. Flipendo, bump it; Mover.IsRelevant).
    /// </summary>
    public partial class GridMover : Mover
    {
        /// <summary>Engine.GridMover var() MoveIncrement.</summary>
        public float MoveIncrement;

        /// <summary>defaultproperties (work/hp1/defaults/Engine/GridMover.txt).</summary>
        public GridMover()
        {
            MoveIncrement = 64.0f;        // Engine.GridMover.default.MoveIncrement
            InitialState = "BumpMove";    // Engine.GridMover.default.InitialState
            CollisionRadius = 55.0f;      // Engine.GridMover.default.CollisionRadius
            CollisionHeight = 48.0f;      // Engine.GridMover.default.CollisionHeight
            bCollideWorld = true;         // Engine.GridMover.default.bCollideWorld
        }

        /// <summary>state() Engine.GridMover.BumpMove.</summary>
        [State]
        public class BumpMove : ActorState
        {
            /// <summary>
            /// Engine.GridMover.BumpMove.Bump: a relevant bumper becomes the instigator; key 1 = the current offset
            /// moved by MoveIncrement along the dominant horizontal axis away from the bumper; then label Move.
            /// </summary>
            public override void Bump(Actor a, Actor Other)
            {
                var self = (GridMover)a;
                if (!self.IsRelevant(Other)) return;
                self.SavedTrigger = Other;
                self.Instigator = Other as Pawn;
                self.KeyPos[1] = self.Location - self.BasePos;
                Vector offset = Other.Location - self.Location;
                if (UScript.Abs(offset.X) > UScript.Abs(offset.Y))
                {
                    if (offset.X > 0f) self.KeyPos[1].X -= self.MoveIncrement;
                    else self.KeyPos[1].X += self.MoveIncrement;
                }
                else
                {
                    if (offset.Y > 0f) self.KeyPos[1].Y -= self.MoveIncrement;
                    else self.KeyPos[1].Y += self.MoveIncrement;
                }
                self.GotoState("BumpMove", "Move");
            }

            static readonly string[] _labels = { "Move" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Engine.GridMover.BumpMove code (Move:): no bumps; optional delay; open to key 1; FinishedOpening; key 0
            /// again (the new position is the base); StayOpenTime; once-only movers stop here; bumps again.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (GridMover)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("Bump");
                        if (self.DelayTime > 0f) { self.bDelaying = true; self.Sleep(self.DelayTime); return 100; }
                        goto case 100;
                    case 100: self.DoOpen(); self.FinishInterpolation(); return 101;
                    case 101: self.FinishedOpening(); return 102;   // triggers Event (may change states)
                    case 102:
                        self.KeyNum = 0; self.PrevKeyNum = 0;
                        self.Sleep(self.StayOpenTime); return 103;
                    case 103:
                        if (self.bTriggerOnceOnly) { self.GotoState(Name.None); return Stop; }
                        self.Enable("Bump");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Engine.LoopMover (work/hp1/src/Engine/LoopMover.uc): once triggered it moves key to key forever
    /// (from the last key straight back to key 0); UnTrigger stops it after the current move.
    /// </summary>
    public partial class LoopMover : Mover
    {
        /// <summary>Engine.LoopMover.NextKeyNum.</summary>
        public int NextKeyNum;

        /// <summary>Engine.LoopMover.BeginPlay: start at key 0, then Mover.BeginPlay.</summary>
        public override void Global_BeginPlay()
        {
            KeyNum = 0;
            base.Global_BeginPlay();
        }

        /// <summary>Engine.LoopMover.DoOpen: interpolate to NextKeyNum in MoveTime with the opening sound.</summary>
        public override void DoOpen()
        {
            bOpening = true;
            bDelaying = false;
            InterpolateTo((byte)NextKeyNum, MoveTime);
            PlaySound(OpeningSound, SoundSlot.None);
            AmbientSound = MoveAmbientSound;
        }

        /// <summary>
        /// Engine.LoopMover.LoopMove.InterpolateEnd: nothing (no key-reached events). HP.Sim's Mover.InterpolateEnd is
        /// not state-dispatched, so the state override is this test (same effect).
        /// </summary>
        public override void InterpolateEnd(Actor Other)
        {
            if (IsInState("LoopMove")) return;
            base.InterpolateEnd(Other);
        }

        /// <summary>state() Engine.LoopMover.LoopMove.</summary>
        [State]
        public class LoopMove : ActorState
        {
            /// <summary>Engine.LoopMover.LoopMove.Trigger: start looping (label Open).</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (LoopMover)a;
                self.SavedTrigger = Other;
                self.Instigator = EventInstigator;
                self.SavedTrigger?.BeginEvent();   // accessed none: no-op
                self.GotoState("LoopMove", "Open");
            }

            /// <summary>Engine.LoopMover.LoopMove.UnTrigger: finish the current move and stop (label InactiveState).</summary>
            public override void UnTrigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (LoopMover)a;
                self.Enable("Trigger");
                self.SavedTrigger = Other;
                self.Instigator = EventInstigator;
                self.GotoState("LoopMove", "InactiveState");
            }

            /// <summary>Engine.LoopMover.LoopMove.BeginState.</summary>
            public override void BeginState(Actor a) => ((LoopMover)a).bOpening = false;

            static readonly string[] _labels = { "Open", "InactiveState" };
            public override string[] Labels => _labels;

            /// <summary>Engine.LoopMover.LoopMove code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (LoopMover)a;
                switch (pc)
                {
                    case 0: // Open:
                        self.Disable("Trigger");
                        self.NextKeyNum = self.KeyNum + 1;
                        if (self.NextKeyNum >= self.NumKeys) self.NextKeyNum = 0;
                        self.DoOpen();
                        self.FinishInterpolation();
                        return 100;
                    case 100: self.FinishedOpening(); return 101;
                    case 101: self.GotoState("LoopMove", "Open"); return Stop;
                    case 1: // InactiveState:
                        self.FinishInterpolation();
                        return 102;
                    case 102: self.FinishedOpening(); return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Engine.TriggerLight (work/hp1/src/Engine/TriggerLight.uc): a light whose brightness fades between 0
    /// and its placed brightness over ChangeTime when triggered (on / off / toggle / control / pound). Brightness is a
    /// byte (Alpha·InitialBrightness truncated, as the byte property assignment does); presentation reads it.
    /// </summary>
    public partial class TriggerLight : Light
    {
        /// <summary>Engine.TriggerLight variables.</summary>
        public float ChangeTime;
        public bool bInitiallyOn;
        public bool bDelayFullOn;
        public float RemainOnTime;
        public float InitialBrightness;
        public float Alpha, Direction;
        public Actor SavedTrigger;
        public float poundTime;

        /// <summary>defaultproperties (work/hp1/defaults/Engine/TriggerLight.txt).</summary>
        public TriggerLight()
        {
            bStatic = false;     // Engine.TriggerLight.default.bStatic
            bHidden = false;     // Engine.TriggerLight.default.bHidden
            RemoteRole = ENetRole.ROLE_SimulatedProxy; // Engine.TriggerLight.default.RemoteRole
            bMovable = true;     // Engine.TriggerLight.default.bMovable
        }

        /// <summary>
        /// Engine.TriggerLight.BeginPlay: Tick off, remember the brightness, start fully on or off, no drawing.
        /// (SetInitialState's GotoState afterwards re-enables Tick, as in UE1: it resets the probe mask.)
        /// </summary>
        public override void Global_BeginPlay()
        {
            Disable("Tick");
            InitialBrightness = LightBrightness;
            if (bInitiallyOn) { Alpha = 1.0f; Direction = 1.0f; }
            else { Alpha = 0.0f; Direction = -1.0f; }
            DrawType = EDrawType.DT_None;
        }

        /// <summary>Engine.TriggerLight.Tick: move Alpha by Direction·dt/ChangeTime, stop at 0/1, set the brightness.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            Alpha += Direction * DeltaTime / ChangeTime;
            if (Alpha > 1.0f)
            {
                Alpha = 1.0f;
                Disable("Tick");
                SavedTrigger?.EndEvent();
            }
            else if (Alpha < 0.0f)
            {
                Alpha = 0.0f;
                Disable("Tick");
                SavedTrigger?.EndEvent();
            }
            if (!bDelayFullOn) LightBrightness = (byte)UMath.Ftol(Alpha * InitialBrightness);
            else if ((Direction > 0f && Alpha != 1f) || Alpha == 0f) LightBrightness = 0;
            else LightBrightness = (byte)UMath.Ftol(InitialBrightness);
        }

        void Retrigger(Actor Other)
        {
            SavedTrigger?.EndEvent();
            SavedTrigger = Other;
            SavedTrigger?.BeginEvent();
        }

        /// <summary>state() Engine.TriggerLight.TriggerTurnsOn.</summary>
        [State]
        public class TriggerTurnsOn : ActorState
        {
            /// <summary>Engine.TriggerLight.TriggerTurnsOn.Trigger: fade on.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerLight)a;
                self.Retrigger(Other);
                self.Direction = 1.0f;
                self.Enable("Tick");
            }
        }

        /// <summary>state() Engine.TriggerLight.TriggerTurnsOff.</summary>
        [State]
        public class TriggerTurnsOff : ActorState
        {
            /// <summary>Engine.TriggerLight.TriggerTurnsOff.Trigger: fade off.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerLight)a;
                self.Retrigger(Other);
                self.Direction = -1.0f;
                self.Enable("Tick");
            }
        }

        /// <summary>state() Engine.TriggerLight.TriggerToggle.</summary>
        [State]
        public class TriggerToggle : ActorState
        {
            /// <summary>Engine.TriggerLight.TriggerToggle.Trigger: reverse the fade.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerLight)a;
                self.Retrigger(Other);
                self.Direction *= -1f;
                self.Enable("Tick");
            }
        }

        /// <summary>state() Engine.TriggerLight.TriggerControl.</summary>
        [State]
        public class TriggerControl : ActorState
        {
            /// <summary>Engine.TriggerLight.TriggerControl.Trigger: away from the initial state.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerLight)a;
                self.Retrigger(Other);
                self.Direction = self.bInitiallyOn ? -1.0f : 1.0f;
                self.Enable("Tick");
            }

            /// <summary>Engine.TriggerLight.TriggerControl.UnTrigger: back to the initial state.</summary>
            public override void UnTrigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerLight)a;
                self.Retrigger(Other);
                self.Direction = self.bInitiallyOn ? 1.0f : -1.0f;
                self.Enable("Tick");
            }
        }

        /// <summary>state() Engine.TriggerLight.TriggerPound.</summary>
        [State]
        public class TriggerPound : ActorState
        {
            /// <summary>Engine.TriggerLight.TriggerPound.Timer: reverse every ChangeTime until RemainOnTime has passed.</summary>
            public override void Timer(Actor a)
            {
                var self = (TriggerLight)a;
                if (self.poundTime >= self.RemainOnTime) self.Disable("Timer");
                self.poundTime += self.ChangeTime;
                self.Direction *= -1f;
                self.SetTimer(self.ChangeTime, false);
            }

            /// <summary>Engine.TriggerLight.TriggerPound.Trigger: start pounding.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerLight)a;
                self.Retrigger(Other);
                self.Direction = 1f;
                self.poundTime = self.ChangeTime;
                self.SetTimer(self.ChangeTime, false);
                self.Enable("Timer");
                self.Enable("Tick");
            }
        }
    }
}

namespace HP.Game.HP1.Engine
{
    /// <summary>Hand port of Engine.LocationID (work/hp1/src/Engine/LocationID.uc).</summary>
    public partial class LocationID
    {
        /// <summary>
        /// Engine.LocationID.PostBeginPlay: Super. Not the original: the zone's LocationID chain (Region.Zone.LocationID /
        /// NextLocation) is not kept — HP.Sim's ZoneInfo has no LocationID and nothing in HP1 reads it (network location
        /// names only); no gameplay effect.
        /// </summary>
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();
    }
}

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>Hand port of HarryPotter.TransTeachersDesk (work/hp1/src/HarryPotter/TransTeachersDesk.uc).</summary>
    public partial class TransTeachersDesk
    {
        /// <summary>auto state HarryPotter.TransTeachersDesk.defaultState.</summary>
        public partial class defaultState
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.TransTeachersDesk.defaultState code: PHYS_Walking (it settles on the floor).</summary>
            public override int Code(HP.Sim.Engine.Actor a, int pc)
            {
                if (pc == 0) a.SetPhysics(HP.Sim.Engine.EPhysics.PHYS_Walking);
                return Stop;
            }
        }
    }
}
