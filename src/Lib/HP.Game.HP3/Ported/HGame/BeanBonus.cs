using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

// H3.12: the challenge's bean bonus round (HGame.BeanBonusGame, the HUD timer kwGame.KWHud.SetHudTimer/ClearHudTimer,
// kwGame.KWHudItemTimer, HGame.HudItemTimer). The timer item counts down in the world tick as the original's state Tick;
// its drawing (RenderHud, the blinking icon) is the presentation's (Unity reads Current/Length/Active and textureIcon).
// Not ported (labelled): the tick and pulse sounds' Camera.PlaySound (the pulse/tick bookkeeping is kept, no sound).
namespace HP.Game.HP3.HGame
{
    public partial class BeanBonusGame
    {
        /// <summary>BeanBonusGame.Trigger: once only — PlayMiniGame.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (done) return;
            done = true;
            GotoState("PlayMiniGame");
        }

        public partial class PlayMiniGame
        {
            /// <summary>PlayMiniGame.BeginState: the first KWHeroController of the controller list puts the HUD timer on
            /// this actor for TimeLimit seconds (no loop).</summary>
            public override void BeginState(Actor self)
            {
                var g = (BeanBonusGame)self;
                var hc = Hp3Game.GetHeroController(g.XLevel);
                if (hc != null) Hp3Game.HudOf(hc)?.SetHudTimer(g, g.TimeLimit, false);
            }

            /// <summary>PlayMiniGame.Timer: the time is up — EventName (the level's TimerDone → the exit scene).</summary>
            public override void Timer(Actor self)
            {
                var g = (BeanBonusGame)self;
                g.TriggerEvent(g.EventName, g, null);
            }
        }
    }

    public partial class HudItemTimer
    {
        /// <summary>HudItemTimer.PreBeginPlay: the HP3 menu timer textures (names only in the sim).</summary>
        public override void Global_PreBeginPlay()
        {
            textureIcon = null; textureEmpty = null;   // DynamicLoadObject("HP3_Menu.A_Misc.Timer"/"…Timer_Empty") — presentation
            tIcon = textureIcon; tEmpty = textureEmpty;
        }

        public new partial class HudTimerActive
        {
            /// <summary>HudTimerActive.BeginState: the tick sound a second in; the last 10 s blink on the challenge B maps
            /// and the bean bonus level (crb, dlb, glb, bb).</summary>
            public override void BeginState(Actor self)
            {
                var t = (HudItemTimer)self;
                t.TickTime = t.Current - 1f;
                t.toggleTime = 0f;
                string id = t.Level?.ID ?? "";
                if (EqI(id, "crb") || EqI(id, "dlb") || EqI(id, "glb") || EqI(id, "bb"))
                {
                    t.toggleTime = 10f;
                    t.toggleOn = false;
                }
            }

            /// <summary>HudTimerActive.Tick: count down while Active; at 0 restart (loop) or fade out; the blink toggles
            /// every 0.5 s in the last toggleTime seconds, the tick every 0.516 s before (sounds not played, labelled).</summary>
            public override void Tick(Actor self, float Delta)
            {
                var t = (HudItemTimer)self;
                if (t.Active) t.Current -= Delta;
                if (t.Current <= 0f)
                {
                    if (t.Loop) { t.Current = t.Length; t.GotoState("HudTimerActive"); }
                    else t.GotoState("FadeOut");
                }
                else if (t.Current <= t.toggleTime)
                {
                    t.TickTime = -100f;
                    t.bTimerIconShown = t.toggleOn;   // textureIcon = toggleOn ? tIcon : None (PulseSound when on)
                    t.toggleOn = !t.toggleOn;
                    t.toggleTime -= 0.5f;
                }
                else if (t.Current <= t.TickTime)
                {
                    t.TickTime -= 0.516f;   // Camera.PlaySound(TickSound) — not played (labelled)
                }
            }
        }

        /// <summary>Not the original: whether the blinking timer icon is drawn now (HudTimerActive swaps textureIcon to
        /// None and back; the sim keeps no textures).</summary>
        public bool bTimerIconShown = true;
    }
}

namespace HP.Game.HP3.kwGame
{
    public partial class KWHud
    {
        /// <summary>KWHud.SetHudTimer: fade the timer item (HudItems[8]) in and start it on aOther.</summary>
        public virtual void SetHudTimer(Actor aOther, float NewTimerRate, bool bLoop)
        {
            (Item(8) as KWHudItemFade)?.DoFadeIn();
            Item(8)?.SetHudTimer(aOther, NewTimerRate, bLoop);
        }

        /// <summary>KWHud.ClearHudTimer.</summary>
        public virtual void ClearHudTimer() => Item(8)?.ClearHudTimer();
    }

    public partial class KWHudItemTimer
    {
        /// <summary>KWHudItemTimer.SetHudTimer: the length, active, aOther's Timer set to the same length, HudTimerActive.</summary>
        public override void SetHudTimer(Actor aOther, float NewTimerRate, bool bLoop)
        {
            Loop = bLoop;
            Length = NewTimerRate;
            Current = NewTimerRate;
            Active = true;
            aOther.SetTimer(Length, Loop);
            GotoState("HudTimerActive");
        }

        /// <summary>KWHudItemTimer.StopHudTimer (toggles, as the original).</summary>
        public override void StopHudTimer() => Active = !Active;

        /// <summary>KWHudItemTimer.ClearHudTimer.</summary>
        public override void ClearHudTimer() => GotoState("FadeOut");

        public partial class HudTimerActive
        {
            /// <summary>KWHudItemTimer.HudTimerActive.Tick (HudItemTimer overrides it).</summary>
            public override void Tick(Actor self, float Delta)
            {
                var t = (KWHudItemTimer)self;
                if (t.Active) t.Current -= Delta;
                if (t.Current <= 0f)
                {
                    if (t.Loop) { t.Current = t.Length; t.GotoState("HudTimerActive"); }
                    else t.GotoState("FadeOut");
                }
            }
        }
    }
}
