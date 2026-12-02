using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1
{
    /// <summary>
    /// Not the original (owner feedback F6 and 2026-11-13 #6, modern option "Skip cut scenes"): skipping HP1 cut scenes.
    /// The shipped game cannot skip a cut scene (HPBase.CutScene.CutSkip exists but nothing calls it).
    /// • <see cref="SkipLines"/>: a press skips the current line of every playing cut scene with the original's own
    ///   CutSkip (every cast member's wait to 0).
    /// • <see cref="RunToEnd"/>: a long hold skips the whole sequence: the simulation is run on, tick by tick with
    ///   neutral input (the player has no control during a cut scene), until player 1's HUD leaves the cut scene — the
    ///   end state is the one the cut scene itself produces, nothing is set by hand. The host decides (the caller steps
    ///   its own simulation; online clients follow its snapshots).
    /// The sequence is "player 1 is captured by a cut scene": player 1's HUD in cut-scene mode (baseHud.bCutSceneMode,
    /// the original's "a cut scene is running" flag) with a CutScene as its curCutScene (set by CAPTURE of the Harry
    /// cast member), while some cut scene still plays. Lessons, scrolls, chess and NPC dialogs also set the HUD's
    /// cut-scene mode but are not cut scenes: they are not run to an end.
    /// The run also finishes the end-of-scene camera transition (owner feedback 2026-11-14, genfix): skipped lines
    /// let player 1's Harry reach his RELEASE before the camera's cast member reaches its own, so the camera kept
    /// gliding under the scene's control (Lev_Tut1 intro: 651 ticks ≈ 11 s, watched 61) while the player could already
    /// move. <see cref="CameraSettling"/>: the run goes on (same neutral-input ticks) while player 1's camera is still
    /// a cast member of a playing scene (BaseCam CutState) or is still gliding back behind Harry in Standardstate
    /// (≤ 300 uu/s, GeneralStationaryModeCamera bMoveQuick) — the state the original camera reaches by itself when the
    /// player waits; at most <see cref="MaxSettleTicks"/>.
    /// </summary>
    public static class CutSceneSkip
    {
        /// <summary>Player 1's Harry (PlayerIndex 0, the original's playerHarry), or null.</summary>
        public static baseHarry Player1(World w)
        {
            foreach (var a in w.Actors)
                if (a is baseHarry h && !h.bDeleteMe && h.PlayerIndex == 0) return h;
            return null;
        }

        /// <summary>Some cut scene is playing.</summary>
        public static bool AnyPlaying(World w)
        {
            foreach (var a in w.Actors)
                if (a is CutScene cs && !cs.bDeleteMe && cs.bPlaying) return true;
            return false;
        }

        /// <summary>Player 1 is held by a cut scene (see the class summary): the whole sequence can be skipped.</summary>
        public static bool SequenceRunning(World w)
        {
            var hud = Player1(w)?.myHUD as baseHud;
            return hud != null && hud.bCutSceneMode && hud.curCutScene is CutScene && AnyPlaying(w);
        }

        /// <summary>The original's CutSkip on every playing cut scene; returns how many were skipped.</summary>
        public static int SkipLines(World w)
        {
            int n = 0;
            foreach (var a in w.Actors)
                if (a is CutScene cs && !cs.bDeleteMe && cs.bPlaying) { cs.CutSkip(); n++; }
            return n;
        }

        /// <summary>
        /// Runs the running sequence to its end: <paramref name="step"/> (one simulation tick with neutral input, the
        /// caller's) while <see cref="SequenceRunning"/>, until <paramref name="stop"/> says so (a level change or a load
        /// was requested) or <paramref name="maxTicks"/> ran. With <paramref name="skipLines"/> every tick first skips
        /// the current lines (<see cref="SkipLines"/>: waits end at once, movements and animations still take their
        /// time), which is what holding the line skip would do, in fewer ticks. With <paramref name="settleCamera"/> the
        /// run goes on until player 1's camera has finished its end-of-scene transition (<see cref="Run"/>). Returns the
        /// ticks run.
        /// </summary>
        public static int RunToEnd(World w, Action step, Func<bool> stop = null, int maxTicks = DefaultMaxTicks, bool skipLines = true,
            bool settleCamera = true)
        {
            int ran = 0;
            var run = new Run(w, settleCamera);
            while (ran < maxTicks && run.Continues() && (stop == null || !stop()))
            {
                if (skipLines) SkipLines(w);
                run.BeforeStep();
                step();
                ran++;
            }
            return ran;
        }

        /// <summary>
        /// One sequence skip in progress (<see cref="RunToEnd"/>, GameSession.Skip): <see cref="Continues"/> while the
        /// sequence runs, then while the camera settles (<see cref="CameraSettling"/>, at most <see cref="MaxSettleTicks"/>).
        /// Call <see cref="BeforeStep"/> before each simulation tick.
        /// </summary>
        public sealed class Run
        {
            readonly World _w;
            readonly bool _settle;
            Vector _cam;
            bool _stepped, _camStandard;
            /// <summary>Ticks run after the sequence ended (camera settling).</summary>
            public int SettleTicks { get; private set; }

            public Run(World w, bool settleCamera = true) { _w = w; _settle = settleCamera; }

            public bool Continues()
            {
                if (SequenceRunning(_w)) return true;
                if (!_settle || !_stepped || SettleTicks >= MaxSettleTicks) return false;
                return CameraSettling(_w, _cam, _camStandard);
            }

            public void BeforeStep()
            {
                if (_stepped && !SequenceRunning(_w)) SettleTicks++;
                _stepped = true;
                var cam = Player1(_w)?.Cam;
                _cam = cam?.Location ?? default;
                _camStandard = cam != null && cam.IsInState("Standardstate");
            }
        }

        /// <summary>
        /// Player 1's camera is still in its end-of-scene transition: a cast member of a playing cut scene that has not
        /// finished its script (CutState: moved and aimed by the scene), or following Harry in Standardstate and still
        /// moving (moved ≥ <see cref="SettledMove"/> uu since <paramref name="before"/>, its location before the last tick;
        /// a camera that only entered Standardstate in the last tick, <paramref name="wasStandard"/> false, has not
        /// started its glide yet).
        /// </summary>
        public static bool CameraSettling(World w, Vector before, bool wasStandard)
        {
            var cam = Player1(w)?.Cam;
            if (cam == null || cam.bDeleteMe) return false;
            if (cam.IsInState("CutState")) return HeldByScene(w, cam);
            if (cam.IsInState("Standardstate")) return !wasStandard || VSize(cam.Location - before) >= SettledMove;
            return false;
        }

        /// <summary><paramref name="a"/> is an unfinished cast member of a playing cut scene.</summary>
        public static bool HeldByScene(World w, Actor a)
        {
            foreach (var x in w.Actors)
                if (x is CutScene cs && !cs.bDeleteMe && cs.bPlaying)
                    for (int k = 0; k < cs.Cast.Length; k++)
                        if (cs.Cast[k].actorName == a && !cs.Cast[k].bFinished) return true;
            return false;
        }

        /// <summary>Camera movement per tick below which it counts as settled (the glide moves 300 uu/s, 5 uu a tick).</summary>
        public const float SettledMove = 0.5f;
        /// <summary>Safety cap of the camera settling after the sequence: 20 s of game time (Lev_Tut1's intro camera
        /// needs ≈ 600 ticks for its last scripted moves after the lines were skipped).</summary>
        public const int MaxSettleTicks = 60 * 20;

        /// <summary>Safety cap of <see cref="RunToEnd"/>: 5 minutes of game time.</summary>
        public const int DefaultMaxTicks = 60 * 60 * 5;
    }
}
