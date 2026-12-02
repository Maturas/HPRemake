using System;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

// H3.11: bump lines — the lines a character says when the player runs into it, and the hints companions waiting in a
// corral give after a while (work/hp3/src/kwGame/BumpLineManager.uc; KWAIController.uc NotifyBump 221, AttemptBumpLine
// 231, DoBumpLine 251, StopBumpLine 379, CheckForDoCorralBumpLine 1261, WaitInCorralNotifyBump 1276, state
// DoingBumpLine 2114). The line comes from BumpSet.int ([set] LineN/Count, prefix_set) and BumpDialog.int ([all] id),
// the sound AllDialog.<id>, the subtitle on the hero's HUD (mini dialogue, no borders).
// **Not the original (labelled):** KWGame.BumpLineMgr is spawned on first use (KWGame.PreBeginPlay spawns it; HP3's
// GameInfo is not an actor in HP.Sim); head-look: HeadLookEnable/SetParameters/LockOnActor (HeadLook.cs: the manager turns
// the neck and head, and the body when the player is far off its facing); DynamicLoadObject of the sound = the GameText lookup.

namespace HP.Game.HP3.kwGame
{
    public partial class BumpLineManager
    {
        public virtual void RegisterBumpLinePawn(KWPawn Speaker, float Duration)
        {
            if (BumpLinePawn != null && BumpLinePawn.Controller is KWAIController c) c.StopBumpLine();
            BumpLinePawn = Speaker;
            SetTimer(Duration, false);
        }

        public virtual bool OKtoDoBumpLine()
        {
            var hc = Hp3Game.GetHeroController(XLevel);
            return BumpLinesEnabled() && !(hc != null && hc.bInCutScene()) && BumpLinePawn == null;
        }

        public virtual void StopCurrentBumpLine()
        {
            if (BumpLinePawn != null && BumpLinePawn.Controller is KWAIController c) c.StopBumpLine();
            BumpLinePawn = null;
        }

        public virtual void EnableBumpLines(bool bEnable) { if (bEnable) BumpLineDefeatCount--; else BumpLineDefeatCount++; }
        public virtual bool BumpLinesEnabled() => BumpLineDefeatCount == 0;
        public virtual bool IsBumpLinesActive() => BumpLinePawn != null;
        public override void Global_Timer() => StopCurrentBumpLine();
    }

    public static partial class Hp3Game
    {
        /// <summary>KWGame(Level.Game).BumpLineMgr (spawned on first use, see the file note).</summary>
        public static BumpLineManager BumpLineMgr(World w)
        {
            var m = w.AllActors<BumpLineManager>().FirstOrDefault(a => !a.bDeleteMe);
            return m ?? w.Level?.Spawn(typeof(BumpLineManager)) as BumpLineManager;
        }
    }

    public partial class KWAIController
    {
        /// <summary>Engine.Controller.NotifyBump, dispatched through the state (APawn::NotifyBump).</summary>
        public override bool Ue2NotifyBump(Actor Other) => NotifyBump(Other);

        public virtual bool Global_NotifyBump(Actor Other)
        {
            if (KWPawn == null) return false;
            AttemptBumpLine(Other);
            return false;
        }

        static readonly bool _bumpDebug = Environment.GetEnvironmentVariable("HP3_BUMPDBG") == "1";

        public virtual float AttemptBumpLine(Actor Other)
        {
            if (_bumpDebug) CutLog.Add(XLevel, $"attempt {Pawn?.ObjectName} other {Other?.ObjectName} main {(Other as KWPawn)?.bIsMainPlayer} last {fLastBumpTime:0.0}");
            if (Other is KWPawn kp && kp.bIsMainPlayer && Level.TimeSeconds - fLastBumpTime > 0.75f) return DoBumpLine();
            return 0f;
        }

        public virtual float DoBumpLine(bool bJustTalk = false, string AlternateBumpLineSet = "")
        {
            var mgr = Hp3Game.BumpLineMgr(XLevel);
            if (_bumpDebug) CutLog.Add(XLevel, $"bump? {Pawn?.ObjectName} mgr {mgr?.ObjectName} ok {mgr?.OKtoDoBumpLine()} use {KWPawn?.bUseBumpLine} set {KWPawn?.BumpLineSet} state {GetStateName()}");
            if (mgr == null || !mgr.OKtoDoBumpLine()) return 0f;
            if (KWPawn == null || (!KWPawn.bUseBumpLine && !bJustTalk)) return 0f;
            if (!string.IsNullOrEmpty(AlternateBumpLineSet)) { }
            else if (!string.IsNullOrEmpty(KWPawn.AlternateBumpLineSet)) AlternateBumpLineSet = KWPawn.AlternateBumpLineSet;
            else if (string.IsNullOrEmpty(KWPawn.BumpLineSet)) return 0f;
            string section;
            int count, idx;
            if (!string.IsNullOrEmpty(AlternateBumpLineSet))
            {
                section = AlternateBumpLineSet;
                count = (int)ToFloat(XLevel.Localize(section, "Count", "BumpSet"));
                idx = Rand(Math.Max(1, count));
            }
            else
            {
                section = !string.IsNullOrEmpty(KWPawn.BumpLineSetPrefix) ? KWPawn.BumpLineSetPrefix + "_" + KWPawn.BumpLineSet : KWPawn.BumpLineSet;
                count = (int)ToFloat(XLevel.Localize(section, "Count", "BumpSet"));
                if (KWPawn.bDoRandomBumpLine)
                {
                    idx = Rand(Math.Max(1, count));
                    if (idx == iLastRandomBumpLine && count > 0) idx = (idx + 1) % count;
                    iLastRandomBumpLine = idx;
                }
                else
                {
                    idx = iCurBumpLine;
                    iCurBumpLine = iCurBumpLine + 1 < count ? iCurBumpLine + 1 : 0;
                }
            }
            string id = XLevel.Localize(section, "line" + idx, "BumpSet");
            if (InStr(id, "<") > -1) return 0f;
            string text = XLevel.Localize("all", id, "BumpDialog");
            if (InStr(text, "<?") > -1) return 0f;
            SavedPreBumpControllerState = GetStateName();
            SavedPreBumpPawnState = Pawn.GetStateName();
            string snd = "AllDialog." + id;
            bool haveSound = XLevel.GameText != null && XLevel.GameText.TryGetSound(snd, out _, out _);
            float dur = haveSound ? Hp3Game.SoundDuration(XLevel, snd) : Len(text) * 0.01f + 3f;
            mgr.RegisterBumpLinePawn(KWPawn, dur + 0.5f);
            text = KWPawn.HandleFacialExpression(ref text, (int)dur);
            if (haveSound) KWPawn.PlaySound(new ObjRef(snd), (byte)global::HP.Game.HP3.Core.Object.ESoundSlot.SLOT_Talk, 1.4f, false, 100000f, null, true);
            var hud = Hp3Game.HudOf(Level.PlayerHeroActor?.Controller as PlayerController);
            if (hud != null) { hud.StartCutScene(true); hud.SetSubtitleText(text, dur); }
            if (!bJustTalk)
            {
                Pawn.SetPhysics(EPhysics.PHYS_Walking);
                KWPawn.HeadLookEnable(true, KWPawn.bTurnToPlayer);
                KWPawn.HeadLookSetParameters(KWPawn.bTurnToPlayer, false);
                KWPawn.HeadLookLockOnActor(Level.PlayerHeroActor);
                Focus = null;
                GotoState("DoingBumpLine");
            }
            CutLog.Add(XLevel, $"bump line {id} by {Pawn.ObjectName}: {text}");
            return dur;
        }

        public virtual void Global_StopBumpLine() => Pawn?.StopSound();

        public virtual bool WaitInCorralNotifyBump(Actor Other)
        {
            float f = AttemptBumpLine(Other);
            if (f > 0f && aCorral is CompanionCorral cc) cc.LastBumpLineTime = Level.TimeSeconds + f;
            return false;
        }

        /// <summary>The corral's idle hint: after IdleHintTimeout without a line, the waiting companion speaks (as if bumped).</summary>
        public virtual bool CheckForDoCorralBumpLine(CompanionCorral cc)
        {
            if (_bumpDebug) CutLog.Add(XLevel, $"corral hint? {Pawn?.ObjectName} cc {cc?.ObjectName} t {Level.TimeSeconds:0.0} last {cc?.LastBumpLineTime:0.0} timeout {cc?.IdleHintTimeout:0.0}");
            if (cc == null) return false;
            if (Level.TimeSeconds - cc.LastBumpLineTime > cc.IdleHintTimeout)
            {
                if (!IsInState("stateWaitInCorral2")) GotoState("stateWaitInCorral2");
                NotifyBump(Level.PlayerHeroActor);
                cc.IdleHintTimeout = RandRange(cc.IdleHintTimeoutMin, cc.IdleHintTimeoutMax);
                return true;
            }
            return false;
        }

        public partial class DoingBumpLine
        {
            public override void BeginState(Actor self)
            {
                var c = (KWAIController)self;
                if (c.Pawn != null) { c.Pawn.Acceleration = Vector.Zero; c.Pawn.Velocity = Vector.Zero; }
            }

            public override bool NotifyBump(KWAIController self, Actor Other) => false;

            public override void StopBumpLine(KWAIController self)
            {
                self.Global_StopBumpLine();
                self.FinishBumpLine();
            }

            public override void FinishBumpLine(KWAIController self)
            {
                var hud = Hp3Game.HudOf(self.Level.PlayerHeroActor?.Controller as PlayerController);
                hud?.EndCutScene();
                self.Pawn?.SetPhysics(EPhysics.PHYS_Walking);
                self.KWPawn?.HeadLookEnable(false);
                self.fLastBumpTime = self.Level.TimeSeconds;
                if (self.SavedPreBumpControllerState != (Name)self.GetType().Name && !self.SavedPreBumpControllerState.IsNone)
                    self.GotoState(self.SavedPreBumpControllerState);
                else self.GotoState(Name.None);
            }
        }
    }
}
