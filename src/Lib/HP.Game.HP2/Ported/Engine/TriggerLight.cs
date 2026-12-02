using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of HP2's Engine.TriggerLight (work/hp2/src/Engine/TriggerLight.uc; H2.12 follow-up, hp2quid2: the last
    /// scaffold-only class the HP.Coverage rerun found placed — Adv1Willow ×7, one more map ×1). A light whose brightness
    /// fades between 0 and its placed brightness over ChangeTime when triggered (on / off / toggle / control / pound).
    /// HP2 over HP1: Tick is never disabled (BeginPlay does not, the end of a fade does not); OnTime counts up every tick
    /// and once it passes RemainOnTime the light is put out and fades towards off (TriggerTurnsOn resets OnTime). The
    /// brightness is a byte (Alpha·InitialBrightness truncated, as the byte property assignment does); presentation reads it.
    /// </summary>
    public partial class TriggerLight : Light
    {
        /// <summary>Engine.TriggerLight variables.</summary>
        public float ChangeTime;
        public bool bInitiallyOn;
        public bool bDelayFullOn;
        public float RemainOnTime;
        public float OnTime;
        public float InitialBrightness;
        public float Alpha, Direction;
        public Actor SavedTrigger;
        public float poundTime;

        /// <summary>defaultproperties (work/hp2/src/Engine/TriggerLight.uc).</summary>
        public TriggerLight()
        {
            bStatic = false;     // Engine.TriggerLight.default.bStatic
            bHidden = false;     // Engine.TriggerLight.default.bHidden
            RemoteRole = ENetRole.ROLE_SimulatedProxy; // Engine.TriggerLight.default.RemoteRole
            bMovable = true;     // Engine.TriggerLight.default.bMovable
        }

        /// <summary>Engine.TriggerLight.BeginPlay: remember the brightness, start fully on or off, no drawing.</summary>
        public override void Global_BeginPlay()
        {
            InitialBrightness = LightBrightness;
            if (bInitiallyOn) { Alpha = 1.0f; Direction = 1.0f; }
            else { Alpha = 0.0f; Direction = -1.0f; }
            DrawType = EDrawType.DT_None;
        }

        /// <summary>Engine.TriggerLight.Tick: past RemainOnTime the light goes out and turns off; Alpha moves by
        /// Direction·dt/ChangeTime and stops at 0/1 (telling the saved trigger EndEvent); the brightness follows.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            OnTime += DeltaTime;
            if (OnTime > RemainOnTime)
            {
                LightBrightness = 0;
                Direction = -1.0f;
            }
            Alpha += Direction * DeltaTime / ChangeTime;
            if (Alpha > 1.0f)
            {
                Alpha = 1.0f;
                SavedTrigger?.EndEvent();
            }
            else if (Alpha < 0.0f)
            {
                Alpha = 0.0f;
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
            SavedTrigger?.BeginEvent();   // Accessed None in the original when triggered without an instigator
        }

        /// <summary>state() Engine.TriggerLight.TriggerTurnsOn.</summary>
        [State]
        public class TriggerTurnsOn : ActorState
        {
            /// <summary>Engine.TriggerLight.TriggerTurnsOn.Trigger: fade on, the on time restarted.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerLight)a;
                self.Retrigger(Other);
                self.Direction = 1.0f;
                self.OnTime = 0.0f;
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
