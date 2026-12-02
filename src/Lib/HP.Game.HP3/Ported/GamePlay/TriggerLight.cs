using System;
using HP.Sim;
using HP.Sim.Engine;

// H3.11: GamePlay.TriggerLight (work/hp3/src/GamePlay/TriggerLight.uc) — the Dementor car's lights (TL1–TL4,
// DementorLightening) fade on/off when the encounter's dispatchers trigger them. Alpha runs toward the direction at
// 1/ChangeTime per second; LightBrightness follows (or snaps with bDelayFullOn); the trigger's Begin/EndEvent bracket
// the fade. **Not the original:** HP.Sim's LightBrightness is a byte (UE2: float) — rounded and clamped to 0..255.

namespace HP.Game.HP3.GamePlay
{
    public partial class TriggerLight
    {
        static byte B(float v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);

        public override void Global_BeginPlay()
        {
            InitialBrightness = LightBrightness;
            if (bInitiallyOn) { Alpha = 1f; direction = 1f; }
            else { Alpha = 0f; direction = -1f; }
            DrawType = EDrawType.DT_None;
        }

        public override void Global_Tick(float DeltaTime)
        {
            Alpha += direction * DeltaTime / ChangeTime;
            if (Alpha > 1f)
            {
                Alpha = 1f;
                Disable("Tick");
                SavedTrigger?.EndEvent();
            }
            else if (Alpha < 0f)
            {
                Alpha = 0f;
                Disable("Tick");
                SavedTrigger?.EndEvent();
            }
            if (!bDelayFullOn) LightBrightness = B(Alpha * InitialBrightness);
            else if ((direction > 0f && Alpha != 1f) || Alpha == 0f) LightBrightness = 0;
            else LightBrightness = B(InitialBrightness);
        }

        void Begin(Actor Other)
        {
            SavedTrigger?.EndEvent();
            SavedTrigger = Other;
            SavedTrigger?.BeginEvent();
        }

        public partial class TriggerTurnsOn
        {
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                var l = (TriggerLight)self; l.Begin(Other); l.direction = 1f; l.Enable("Tick");
            }
        }

        public partial class TriggerTurnsOff
        {
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                var l = (TriggerLight)self; l.Begin(Other); l.direction = -1f; l.Enable("Tick");
            }
        }

        public partial class TriggerToggle
        {
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                var l = (TriggerLight)self; l.Begin(Other); l.direction *= -1f; l.Enable("Tick");
            }
        }

        public partial class TriggerControl
        {
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                var l = (TriggerLight)self; l.Begin(Other); l.direction = l.bInitiallyOn ? -1f : 1f; l.Enable("Tick");
            }

            public override void UnTrigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                var l = (TriggerLight)self; l.Begin(Other); l.direction = l.bInitiallyOn ? 1f : -1f; l.Enable("Tick");
            }
        }

        public partial class TriggerPound
        {
            public override void Timer(Actor self)
            {
                var l = (TriggerLight)self;
                if (l.poundTime >= l.RemainOnTime) l.Disable("Timer");
                l.poundTime += l.ChangeTime;
                l.direction *= -1f;
                l.SetTimer(l.ChangeTime, false);
            }

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                var l = (TriggerLight)self;
                l.Begin(Other);
                l.direction = 1f;
                l.poundTime = l.ChangeTime;
                l.SetTimer(l.ChangeTime, false);
                l.Enable("Timer");
                l.Enable("Tick");
            }
        }
    }
}
