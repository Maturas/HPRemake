using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using HPRemake.Simulation;

namespace HPRemake.Game
{
    /// <summary>
    /// O2 round 3b test tooling (not the original; nothing runs without the switch): -provokeat t:slot[,…] (host, HP2): at
    /// t seconds every visible boss is provoked by that player's Harry (baseBoss.CoopProvokedBy, as his spell hitting it
    /// would), so the online runs can show a partner drawing the boss's attacks.
    /// </summary>
    public sealed partial class GameApp
    {
        readonly List<(float at, int slot)> _provokeAt = ArgProvokes();
        // -healat t[,t…] (host, HP2): at t seconds every player's Harry is at full health (keeps a long automated boss run
        // going: idle pads take every hit and a death reloads the level for the party).
        readonly List<float> _healAt = ArgHeals();

        static List<float> ArgHeals()
        {
            var r = new List<float>();
            if (Arg(Environment.GetCommandLineArgs(), "-healat") is string s)
                foreach (var part in s.Split(','))
                    if (float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var t)) r.Add(t);
            return r;
        }

        static List<(float, int)> ArgProvokes()
        {
            var r = new List<(float, int)>();
            if (Arg(Environment.GetCommandLineArgs(), "-provokeat") is string s)
                foreach (var part in s.Split(','))
                {
                    var kv = part.Split(':');
                    if (kv.Length == 2 && float.TryParse(kv[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var t) && int.TryParse(kv[1], out var slot)) r.Add((t, slot));
                }
            return r;
        }

        bool _straightSawCut, _straightDone;

        /// <summary>-autostraight stops once the first cut scene after the start has ended (the walk into a boss's arena:
        /// pushing on would carry the party into the Chamber's pit). Host and guests read the presented cut-scene flag.</summary>
        bool AutoStraightDone()
        {
            if (_straightDone) return true;
            bool cut = Session?.Presentation != null && Session.Presentation.InCutScene(0);
            if (cut) _straightSawCut = true;
            else if (_straightSawCut) _straightDone = true;
            return _straightDone;
        }

        void AutoProvoke()
        {
            if (Session != null && Session.Role != NetRole.Client && Session.Hp2Sim != null)
                for (int i = _healAt.Count - 1; i >= 0; i--)
                {
                    if (Time.unscaledTime < _healAt[i]) continue;
                    _healAt.RemoveAt(i);
                    for (int s = 0; s < 4; s++)
                        if (Session.Hp2Sim.Host.PawnOf(s) is HP.Game.HP2.hgame.harry h && h.managerStatus != null)
                            h.managerStatus.SetHealthCount(h.managerStatus.GetHealthPotentialCount());
                }
            if (_provokeAt.Count == 0 || Session == null || Session.Role == NetRole.Client || Session.Hp2Sim == null) return;
            float now = Time.unscaledTime;
            for (int i = _provokeAt.Count - 1; i >= 0; i--)
            {
                if (now < _provokeAt[i].at) continue;
                int slot = _provokeAt[i].slot;
                _provokeAt.RemoveAt(i);
                var h = Session.Hp2Sim.Host.PawnOf(slot);
                foreach (var a in Session.Hp2Sim.World.Actors)
                    if (a is HP.Game.HP2.hgame.baseBoss boss && !boss.bDeleteMe) boss.CoopProvokedBy(h);
                Debug.Log($"[GameApp] -provokeat: slot {slot} provokes the bosses");
            }
        }
    }
}