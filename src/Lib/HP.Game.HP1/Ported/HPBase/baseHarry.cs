using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of the HPBase.baseHarry cut-scene interface (work/hp1/src/HPBase/baseHarry.uc): capture/release
    /// (CutDoIdle/CutIdleing, CutRelease), scripted walks (CutMoveTo/CutMovingTo), turns (CutTurnTo/CutTurningTo),
    /// one-shot animations (CutAnimate/CutAnimating), subtitles (ReceiveIconMessage), PlayNamedCutscene.
    /// </summary>
    public partial class baseHarry
    {
        // The Engine.PlayerPawn screen fade (FlashFog, ConstantGlowFog, ClientFadeIn/ClientFadeOut, ViewFlash) the cut
        // scenes use lives in HP.Sim's PlayerPawn (Engine/PlayerPawnView.cs) since the M3 integration.

        // ---- HUD ----

        /// <summary>
        /// baseHud(myHUD) as the cut-scene code uses it (bCutSceneMode, curCutScene). None when no HUD exists (the
        /// original then hits Accessed None and skips the assignment). myHUD and ReceiveIconMessage (subtitles) are the
        /// magic agent's HUD hand-offs (baseHarry.Magic.cs).
        /// </summary>
        public baseHud CutHud() => myHUD as baseHud;

        /// <summary>HPBase.baseHarry.PlayNamedCutscene: start the first CutScene tagged CutName.</summary>
        public virtual bool PlayNamedCutscene(Name CutName)
        {
            foreach (var cut in AllActors<CutScene>(CutName))
            {
                cut.StartPlaying();
                return true;
            }
            return false;
        }

        // ---- capture / release ----

        /// <summary>HPBase.baseHarry.CutRelease: view and desired rotation follow the body; back to PlayerWalking.</summary>
        public virtual void CutRelease()
        {
            ViewRotation = Rotation;
            DesiredRotation = Rotation;
            GotoState("playerWalking");
        }

        /// <summary>HPBase.baseHarry.CutDoIdle.</summary>
        public virtual void CutDoIdle() => GotoState("CutIdleing");

        /// <summary>state HPBase.baseHarry.CutIdleing: stand on the ground breathing, ignore input.</summary>
        public partial class CutIdleing
        {
            /// <summary>HPBase.baseHarry.CutIdleing.PlayerTick: empty.</summary>
            public override void PlayerTick(PlayerPawn self, float DeltaTime) { }
            /// <summary>HPBase.baseHarry.CutIdleing.AltFire: empty.</summary>
            public override void AltFire(baseHarry self, float F) { }
            /// <summary>HPBase.baseHarry.CutIdleing.Fire: empty.</summary>
            public override void Fire(baseHarry self, float F) { }
            /// <summary>HPBase.baseHarry.CutIdleing.AnimEnd: empty.</summary>
            public override void AnimEnd(Actor self) { }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.baseHarry.CutIdleing state code: rotating physics, settle on the ground, loop 'breath'; Loop: Sleep(0.1).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (baseHarry)a;
                switch (pc)
                {
                    case 0:
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        self.Enable("Tick");
                        self.MoveSmooth(new Vector(0f, 0f, -100f)); // make sure on ground
                        self.LoopAnim("breath");
                        goto case 1;
                    case 1:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        // ---- CutMoveTo ----

        /// <summary>
        /// HPBase.baseHarry.CutMoveTo: walk to <paramref name="Dest"/>, then issue <paramref name="cue"/> to the script.
        /// A None destination cues at once (keeps the script from hanging).
        /// </summary>
        public virtual void CutMoveTo(Actor Dest, baseScript script, string cue)
        {
            CutWalkDest = Dest;
            CutNotifyScript = script;
            CutCueString = cue;
            if (Dest == null)
            {
                CutNotifyScript.CutCue(CutCueString);
                CutCueString = "";
                CutNotifyScript = null;
                return;
            }
            SetupMoveTo(Dest);
            GotoState("CutMovingTo");
        }

        /// <summary>HPBase.baseHarry.SetupMoveTo: timeout = horizontal distance / GroundSpeed + 1 s.</summary>
        public virtual void SetupMoveTo(Actor actorDest)
        {
            CutWalkDest = actorDest;
            Vector curLoc = Location;
            Vector dest = CutWalkDest.Location;
            dest.Z = curLoc.Z;
            CutMoveToTimeout = VSize(dest - curLoc) / GroundSpeed;
            CutMoveToTimeout += 1.0f;
            bCutArrived = false;
        }

        /// <summary>state HPBase.baseHarry.CutMovingTo: scripted walk driven from PlayerTick.</summary>
        public partial class CutMovingTo
        {
            /// <summary>
            /// HPBase.baseHarry.CutMovingTo.PlayerTick: head for the destination (same height) at GroundSpeed with
            /// MoveSmooth up 15 / step / down 15 (stairs); arrive with a partial step; after the timeout teleport there
            /// and drop to the floor.
            /// </summary>
            public override void PlayerTick(PlayerPawn p, float fDeltaTime)
            {
                var self = (baseHarry)p;
                if (self.bCutArrived) return;
                Vector curLoc = self.Location;
                Vector dest = self.CutWalkDest.Location;
                dest.Z = curLoc.Z;
                Vector heading = Normal(dest - curLoc);
                self.DesiredRotation = ToRotator(heading);
                self.DesiredRotation.Pitch = 0;
                Vector delta = (heading * self.GroundSpeed) * fDeltaTime;
                delta.Z += 0.1f; // slight up angle to assist climbing stairs
                if (VSize(delta) < VSize(dest - curLoc))
                {
                    self.MoveSmooth(new Vector(0f, 0f, 15f));
                    self.MoveSmooth(delta);
                    self.MoveSmooth(new Vector(0f, 0f, -15f));
                }
                else
                {
                    self.MoveSmooth(new Vector(0f, 0f, 15f));
                    self.MoveSmooth(dest - curLoc);
                    self.MoveSmooth(new Vector(0f, 0f, -15f));
                    self.bCutArrived = true;
                }
                self.CutMoveToTimeout -= fDeltaTime;
                if (self.CutMoveToTimeout < 0f && !self.bCutArrived)
                {
                    self.SetLocation(self.CutWalkDest.Location);
                    self.MoveSmooth(new Vector(0f, 0f, -100f)); // make sure on the floor
                    self.bCutArrived = true;
                }
            }

            /// <summary>HPBase.baseHarry.CutMovingTo.AnimEnd: empty.</summary>
            public override void AnimEnd(Actor self) { }
            /// <summary>HPBase.baseHarry.CutMovingTo.AltFire: empty.</summary>
            public override void AltFire(baseHarry self, float F) { }
            /// <summary>HPBase.baseHarry.CutMovingTo.Fire: empty.</summary>
            public override void Fire(baseHarry self, float F) { }

            static readonly string[] _labels = { "Begin", "moveLoop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HPBase.baseHarry.CutMovingTo state code: walking physics, loop 'run'; poll arrival every 0.1 s; cue the
            /// script, loop 'breath', back to CutIdleing (the MoveTo-based remainder after that GotoState is unreachable).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (baseHarry)a;
                switch (pc)
                {
                    case 0:
                        self.Enable("Tick");
                        self.SetPhysics(EPhysics.PHYS_Walking);
                        self.LoopAnim("run");
                        goto case 1;
                    case 1: // moveLoop: while (!bCutArrived) Sleep(0.1);
                        if (!self.bCutArrived) { self.Sleep(0.1f); return 1; }
                        if (self.CutNotifyScript != null)
                        {
                            self.CutNotifyScript.CutCue(self.CutCueString);
                            self.CutCueString = "";
                            self.CutNotifyScript = null;
                        }
                        self.LoopAnim("breath");
                        self.GotoState("CutIdleing");
                        return Stop;
                }
                return Stop;
            }
        }

        // ---- CutTurnTo ----

        /// <summary>HPBase.baseHarry.CutTurnTo: turn toward <paramref name="Dest"/>, then cue (None cues at once).</summary>
        public virtual void CutTurnTo(Actor Dest, baseScript script, string cue)
        {
            CutTurnDest = Dest;
            CutNotifyScript = script;
            CutCueString = cue;
            if (Dest == null)
            {
                CutNotifyScript.CutCue(CutCueString);
                CutCueString = "";
                CutNotifyScript = null;
                return;
            }
            GotoState("CutTurningTo");
        }

        /// <summary>state HPBase.baseHarry.CutTurningTo.</summary>
        public partial class CutTurningTo
        {
            static readonly string[] _labels = { "Begin", "moveLoop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HPBase.baseHarry.CutTurningTo state code: rotating physics, latent TurnTo, cue, then GotoState('CutIdle') —
            /// a state baseHarry does not have, so Harry ends in no state (faithful; no Lev_Tut1 script turns Harry).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (baseHarry)a;
                switch (pc)
                {
                    case 0:
                        self.Enable("Tick");
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        goto case 1;
                    case 1:
                        self.TurnTo(self.CutTurnDest.Location);
                        return 2;
                    case 2:
                        if (self.CutNotifyScript != null)
                        {
                            self.CutNotifyScript.CutCue(self.CutCueString);
                            self.CutCueString = "";
                            self.CutNotifyScript = null;
                        }
                        self.GotoState("CutIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        // ---- CutAnimate ----

        /// <summary>HPBase.baseHarry.CutAnimate: remember the state, play the animation once in CutAnimating.</summary>
        public virtual void CutAnimate(Name animName, baseScript script, string cue)
        {
            CutAnimName = animName;
            CutSaveState = GetStateName();
            GotoState("CutAnimating");
        }

        /// <summary>state HPBase.baseHarry.CutAnimating.</summary>
        public partial class CutAnimating
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.baseHarry.CutAnimating state code: PlayAnim, FinishAnim, back to the saved state.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (baseHarry)a;
                switch (pc)
                {
                    case 0:
                        self.Enable("Tick");
                        self.PlayAnim(self.CutAnimName);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.GotoState(self.CutSaveState);
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
