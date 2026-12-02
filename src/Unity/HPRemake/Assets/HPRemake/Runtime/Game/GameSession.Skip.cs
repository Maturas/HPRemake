using System.Collections.Generic;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// **Not the original (owner feedback F6 and 2026-11-13 #6, modern option "Skip cut scenes", settings CutSceneSkip):**
    /// while player 1 watches a cut scene (HUD in cut-scene mode: the player has no control, so the keys cannot jump,
    /// cast or throw a cracker), the skip keys — Space (the Jump binding, gamepad South) or the left mouse button (the
    /// Cast binding, gamepad right trigger) — skip:
    /// • a press skips the current line of every playing cut scene (the original's own HPBase.CutScene.CutSkip, never
    ///   called in the shipped game) and silences the spoken line;
    /// • holding <see cref="SkipSequenceHoldSeconds"/> skips the whole sequence (HP.Game.HP1.CutSceneSkip): the
    ///   simulation runs on with neutral input, the lines skipped on the way, until player 1's HUD leaves the cut scene —
    ///   the end state is the one the cut scene produces itself; then on while player 1's camera finishes its
    ///   end-of-scene transition (CutSceneSkip.Run, owner feedback 2026-11-14). The ticks run as fast as the machine allows
    ///   (<see cref="SkipRunBudgetMs"/> per frame) with presentation suppressed: the views keep the last drawn frame, no
    ///   sound starts (music changes are kept), the HUD is drawn once at the end. Saves, level changes and the story
    ///   book still happen on the tick that raises them (the run stops there).
    /// Host-ruled: only the host (or an offline game) skips, with the host's option; online clients follow its snapshots.
    /// The host also honours a remote player's keys (its input frames: Jump / AltFire held) while that player has no
    /// control in the cut scene. A co-op player skips only while hidden by the cut scene or spectating. The key itself
    /// still reaches the simulation as in the original (HPConsole sets bSkipKeyPressed with Space: scrolls, levitation).
    /// (Replaces F6's hold-to-fast-forward at 8×.)
    /// </summary>
    public sealed partial class GameSession
    {
        /// <summary>Hold time that skips the whole cut-scene sequence (owner 2026-11-13: 3 s).</summary>
        public const float SkipSequenceHoldSeconds = 3f;
        /// <summary>Real time per rendered frame spent on the sequence skip's ticks.</summary>
        public const double SkipRunBudgetMs = 25.0;
        /// <summary>The buttons that skip (owner 2026-11-13: left mouse button or Space).</summary>
        public const PlayerButtons SkipButtons = PlayerButtons.Jump | PlayerButtons.AltFire;

        /// <summary>The sequence skip is running its ticks now (presentation suppressed).</summary>
        public bool CutSceneSkipping { get; private set; }
        /// <summary>Skips in this session ("line@tick:n", "seq@tick", "seqend@tick:ticks"): tests and tour log.</summary>
        public readonly List<string> CutSkipLog = new List<string>();
        /// <summary>Ticks run by the last sequence skip.</summary>
        public int LastSkipRunTicks { get; private set; }
        /// <summary>Ticks of the last sequence skip run after the sequence ended, while the camera finished its transition.</summary>
        public int LastSkipSettleTicks { get; private set; }

        float _skipHeldSince = -1f;
        bool _skipHoldUsed;
        int _skipRunTicks, _skipRunStart;
        PlayerInputFrame[] _skipNeutral;
        HP.Game.HP1.CutSceneSkip.Run _skipRun;
        readonly List<SimEvent> _skipMusic = new List<SimEvent>();
        readonly Dictionary<int, bool> _remoteSkipHeld = new Dictionary<int, bool>();

        /// <summary>The simulation the skip acts on: HP1 (HPSimulation) or HP3 (Hp3Simulation, owner feedback N6).</summary>
        ICutSceneSkip SkipSim => Sim as ICutSceneSkip;

        void UpdateCutSceneSkip()
        {
            if (CutSceneSkipping) { ContinueCutSceneSkipRun(SkipRunBudgetMs); return; }
            bool held = false, pressed = false;
            var sk = SkipSim;
            if (Locals != null && !MenuOpen && sk != null)
                foreach (var p in Locals.Players)
                {
                    if (p.Slot < 0 || p.Controls == null || !sk.WatchesCutScene(p.Slot)) continue;
                    held |= p.Controls.Jump.IsPressed() || p.Controls.AltFire.IsPressed();
                    pressed |= p.Controls.Jump.WasPressedThisFrame() || p.Controls.AltFire.WasPressedThisFrame();
                }
            // Remote players (host): the keys from their last input frame, a press = held now and not before.
            if (_frames != null && sk != null)
                foreach (var kv in _remote)
                {
                    int slot = kv.Key;
                    if (slot < 0 || slot >= _frames.Length) continue;
                    var f = _frames[slot];
                    bool h = (f.Buttons & SkipButtons) != 0 && sk.WatchesCutScene(slot);
                    _remoteSkipHeld.TryGetValue(slot, out bool was);
                    _remoteSkipHeld[slot] = h;
                    held |= h;
                    pressed |= h && !was;
                }
            ApplyCutSceneSkip(held, pressed, Time.unscaledTime);
        }

        bool SkipAllowed => S.CutSceneSkip && !Options.DisableCutSceneSkip && Role != NetRole.Client && SkipSim != null && Runner != null && !Runner.Paused;

        /// <summary>One frame of the skip keys: <paramref name="held"/> / <paramref name="pressed"/> this frame, at real time <paramref name="now"/>.</summary>
        public void ApplyCutSceneSkip(bool held, bool pressed, float now)
        {
            if (CutSceneSkipping) return;
            bool allowed = SkipAllowed && SkipSim.InCutScene(0);
            if (!held) _skipHoldUsed = false;
            if (!allowed)
            {
                _skipHeldSince = -1f;
                return;
            }
            if (pressed)
            {
                int n = SkipSim.SkipCutSceneLines();
                Audio?.StopVoices();
                _skipHeldSince = now;
                _skipHoldUsed = false;
                CutSkipLog.Add($"line@{Sim.Tick}:{n}");
            }
            if (!held) _skipHeldSince = -1f;
            if (held && !_skipHoldUsed && _skipHeldSince >= 0f && now - _skipHeldSince >= SkipSequenceHoldSeconds && SkipSim.CutSceneSequenceRunning)
            {
                _skipHoldUsed = true; // one sequence per hold
                StartCutSceneSkipRun();
            }
        }

        void StartCutSceneSkipRun()
        {
            CutSceneSkipping = true;
            _skipRunTicks = 0;
            _skipRunStart = Sim.Tick;
            if (_skipNeutral == null || _skipNeutral.Length != Sim.MaxPlayers) _skipNeutral = new PlayerInputFrame[Sim.MaxPlayers];
            _skipRun = HPSim != null ? new HP.Game.HP1.CutSceneSkip.Run(HPSim.World) : null; // HP1: the sequence, then the camera's end transition
            Runner.GameSpeed = 0f; // the runner's own ticks stop; the skip steps the simulation itself
            SkipSim?.ForceFinishSequence(); // N6: HP3 finishes the scene its own way first (HP1: none, lines only)
            Audio?.StopVoices();
            CutSkipLog.Add($"seq@{Sim.Tick}");
        }

        /// <summary>
        /// Runs sequence-skip ticks for up to <paramref name="budgetMs"/> of real time (≤ 0: until the sequence ends and
        /// player 1's camera has finished its end-of-scene transition, CutSceneSkip.Run, owner feedback 2026-11-14);
        /// returns true when the skip is over. Each tick: the lines skipped (CutSceneSkip.SkipLines), the simulation
        /// stepped with neutral input, the music events applied, the level flow checked (save / travel / book).
        /// </summary>
        public bool ContinueCutSceneSkipRun(double budgetMs)
        {
            if (!CutSceneSkipping) return true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var sk = SkipSim;
            while (true)
            {
                // HP1: the sequence, then the camera's end transition (CutSceneSkip.Run); other games: the sequence only.
                bool more = _skipRun != null ? _skipRun.Continues() : sk != null && sk.CutSceneSequenceRunning;
                if (Runner.Paused || sk == null || !more || _skipRunTicks >= sk.SkipRunMaxTicks)
                {
                    FinishCutSceneSkipRun();
                    return true;
                }
                if (budgetMs > 0 && sw.Elapsed.TotalMilliseconds >= budgetMs) return false;
                sk.SkipCutSceneLines();
                _skipRun?.BeforeStep();
                int tick = Sim.Tick;
                Sim.Step(tick, _skipNeutral);
                _skipRunTicks++;
                if (Audio != null)
                {
                    _skipMusic.Clear();
                    foreach (var e in Sim.Events) if (e.Type == "PlayMusic") _skipMusic.Add(e);
                    if (_skipMusic.Count > 0) Audio.OnTick(_skipMusic);
                }
                // N6: HP3's (and HP2's) streamed music (StreamMusic / StopStreamMusic) changes are kept too.
                if (Hp2Music != null)
                {
                    _skipMusic.Clear();
                    foreach (var e in Sim.Events) if (e.Type == "StreamMusic" || e.Type == "StopStreamMusic") _skipMusic.Add(e);
                    if (_skipMusic.Count > 0) { Hp2Music.Root = Level?.Source?.Game.Root; Hp2Music.Audio = Audio; Hp2Music.OnEvents(_skipMusic); }
                }
                AfterTickFlow(tick);
            }
        }

        void FinishCutSceneSkipRun()
        {
            CutSceneSkipping = false;
            LastSkipRunTicks = _skipRunTicks;
            CutSkipLog.Add($"seqend@{Sim.Tick}:{_skipRunTicks}");
            LastSkipSettleTicks = _skipRun?.SettleTicks ?? 0;
            _skipRun = null;
            Debug.Log($"[Game] cut-scene sequence skipped: ticks {_skipRunStart}..{Sim.Tick} ({_skipRunTicks} ticks, camera settled in {LastSkipSettleTicks}){(Runner.Paused ? " (stopped by the level flow)" : "")}");
            Runner.GameSpeed = S.GameSpeed;
            Runner.ResetInterpolation();
            Audio?.StopVoices();
            Hud?.Render(this);
            if (Role == NetRole.Host) HostTickCompleted();
        }
    }
}
