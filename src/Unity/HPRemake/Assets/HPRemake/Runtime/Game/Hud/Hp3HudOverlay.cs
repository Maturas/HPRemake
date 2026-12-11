using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// HP3 (H3.3) cut-scene helpers: applies the controller's FovAngle to the view while a cut scene has changed it
    /// (KWACTION_FOV) and records the subtitle for tests. The borders and subtitle (kwGame.KWCutTextController) are drawn
    /// on the HUD canvas by <see cref="Hp3HudRenderer"/>. The view fade (FlashScale/FlashFog) is drawn by GameUi
    /// through IPresentationSource.TryReadViewFlash. HP3's skip key (Enter, BypassCutscene) asks the cut scene to
    /// ForceFinish — scenes marked NOBYPASS (the intro) cannot be skipped that way, as in the original; the remake's skip
    /// keys are GameSession.Skip's (N6). It never writes the simulation except through that bypass.
    /// </summary>
    public sealed class Hp3HudOverlay : MonoBehaviour
    {
        GameSession _session;
        /// <summary>The last subtitle shown for player 1 (tests and the status log).</summary>
        public string LastSubtitle { get; private set; }
        /// <summary>Bypass requests sent (tests).</summary>
        public int Bypasses { get; private set; }

        void Awake() => _session = GetComponent<GameSession>();

        void Update()
        {
            if (_session == null || _session.MenuOpen || !(_session.Sim is Hp3Simulation sim) || _session.Locals == null) return;
            // N6: only HP3's own key (defuser.ini Enter = "Use | BypassCutscene | …") bypasses here; the remake's skip
            // keys (Space / left mouse / pad South / right trigger) go through GameSession.Skip (line skip, hold = run the
            // scene to its end), which also covers the NOBYPASS scenes.
            bool skip = false;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) skip = true;
            if (skip && _session.Role != NetRole.Client && sim.InCutScene(0) && sim.BypassCutscene()) Bypasses++;
        }

        void LateUpdate()
        {
            if (_session == null || _session.Locals == null) return;
            var sim = _session.Hp3Sim;
            var remote = _session.Remote;
            LastSubtitle = sim?.ReadSubtitle(0) ?? remote?.Current.Slots[0].Subtitle;
            foreach (var p in _session.Locals.Players)
            {
                if (p.Slot < 0 || p.View == null) continue;
                int slot = p.View.FollowSlot >= 0 ? p.View.FollowSlot : p.Slot;
                float fov = remote?.ScriptFov(slot) ?? 0f;
                if (sim != null)
                {
                    float liveFov = sim.ReadFov(slot, out bool changed);
                    if (changed) fov = liveFov;
                }
                if (fov > 0f) p.View.FovAngle = fov;
                else if (SettingsService.Instance != null) p.View.FovAngle = SettingsService.Instance.Current.FieldOfView;
            }
        }

        // H3.4 (hp3dev4): the borders and the subtitle are drawn by Hp3HudRenderer on the HUD canvas
        // (KWCutTextController's drawing), so -capture screenshots show them; this overlay keeps the bypass and FOV.
    }
}
