using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// Records what HP2's HUD showed for player 1 (tests and the status log): the counters line, the subtitle and whether
    /// the cut-scene borders were drawn. All drawing is HP2's own HUD on the view canvas (<see cref="Hp2HudRenderer"/>:
    /// status icons, challenge score — owner feedback L28 — and, since 2026-11-14, hgame.CutSceneManager's borders and
    /// subtitles). It never writes the simulation (Hp2Simulation.ReadHud / ReadSubtitle).
    /// </summary>
    public sealed class Hp2HudOverlay : MonoBehaviour
    {
        GameSession _session;
        GUIStyle _style, _shadow, _sub, _subShadow;
        Texture2D _black;

        /// <summary>The last HUD line drawn for player 1 (tests and the status log).</summary>
        public string LastLine { get; private set; } = "";
        public string LastSubtitle { get; private set; }
        /// <summary>The cinema borders were drawn for player 1 in the last frame (tests).</summary>
        public bool LastBorders { get; private set; }

        void Awake() => _session = GetComponent<GameSession>();

        void Styles()
        {
            if (_style != null) return;
            _style = new GUIStyle { fontSize = 18, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.86f, 0.45f) } };
            _shadow = new GUIStyle(_style) { normal = { textColor = new Color(0f, 0f, 0f, 0.8f) } };
            _sub = new GUIStyle { fontSize = 20, alignment = TextAnchor.MiddleCenter, wordWrap = true, normal = { textColor = Color.white } };
            _subShadow = new GUIStyle(_sub) { normal = { textColor = new Color(0f, 0f, 0f, 0.85f) } };
            _black = new Texture2D(1, 1);
            _black.SetPixel(0, 0, Color.black);
            _black.Apply();
        }

        void OnDestroy() { if (_black != null) Destroy(_black); }

        static void Shadowed(Rect r, string t, GUIStyle fg, GUIStyle bg)
        {
            GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), t, bg);
            GUI.Label(r, t, fg);
        }

        void OnGUI()
        {
            if (_session == null || _session.MenuOpen || _session.Locals == null || !(_session.Sim is Hp2Simulation sim)) return;
            if (Event.current.type != EventType.Repaint) return;
            Styles();
            foreach (var p in _session.Locals.Players)
            {
                if (p.Slot < 0 || p.View == null || p.View.Camera == null || !p.View.Camera.enabled) continue;
                var px = p.View.Camera.pixelRect;
                // GUI space has y down; the camera's pixelRect has y up.
                var r = new Rect(px.x, Screen.height - px.yMax, px.width, px.height);
                int slot = _session.FollowSlotFor(p.Slot) >= 0 ? 0 : p.Slot;
                bool cut = sim.InCutScene(0);
                // The cut-scene / pop-up borders and the subtitle are HP2's own CutSceneManager drawing now (Hp2HudRenderer,
                // agent hp2unity 2026-11-14); this overlay only records what was drawn (tests, status log).
                var hudOpts = _session.Hud;
                bool modern = hudOpts != null && hudOpts.ModernSubtitles;
                // L28 (2026-11-14): the status icons and the challenge score are HP2's own HUD now (Hp2HudRenderer on the
                // view's canvas); this overlay keeps the cut-scene borders and the subtitle. LastLine stays for tests/logs.
                var h = sim.ReadHud(slot);
                if (h.Present && !h.HideStatus && !cut && p.LocalIndex == 0)
                    LastLine = (h.HasHealth ? $"Health {h.Health}/{h.MaxHealth}   " : "") + $"Beans {h.Beans}   Cards {h.BronzeCards}/{h.SilverCards}/{h.GoldCards}   Gryffindor {h.Gryffindor}"
                             + (h.InChallenge ? $"   Score {h.ChallengeScore}" : "") + (h.HasStars && h.MaxStars > 0 ? $"   Stars {h.Stars}/{h.MaxStars}" : "");
                string sub = sim.ReadSubtitle(0);
                if (p.LocalIndex == 0) { LastSubtitle = sub; LastBorders = !modern && Hp2HudRenderer.BordersDrawn.TryGetValue(p.Slot, out var b) && b; }
            }
        }
    }
}
