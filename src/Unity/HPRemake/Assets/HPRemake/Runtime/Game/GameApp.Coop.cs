using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.InputSystem.LowLevel;

namespace HPRemake.Game
{
    /// <summary>
    /// Automation for the co-op Wingardium Leviosa checks (owner decision 2026-11-19, docs/specs/coop-rules.md §7; not
    /// the original). Test tooling only — nothing here runs without its command-line switch.
    ///   -levat t:slot:Actor[,…]   host (HP1): at t seconds that player's Harry is put 160 uu in front of Actor, facing it,
    ///                             and a Wingardium hit for him is delivered on it (as SPELLLEV.Touch does) — the steering
    ///                             and the stop then come from that player's own input (over the network for a guest)
    ///   -autosteer                with -autoinput: the virtual pads hold the stick back, right, forward, left (1.5 s each)
    ///                             and never jump or cast (steers a levitated block; walks a small square otherwise)
    /// Status-log fields: wb=Name:(x y z)|… (every WingardiumBlock pose this machine draws), lev=Name:slot:dist|… (host:
    /// the props levitating now, their caster's slot and BaseCam distance).
    /// </summary>
    public sealed partial class GameApp
    {
        readonly bool _autoTeleport = Array.Exists(Environment.GetCommandLineArgs(), x => string.Equals(x, "-autoteleport", StringComparison.OrdinalIgnoreCase));
        readonly bool _autoStraight = Array.Exists(Environment.GetCommandLineArgs(), x => string.Equals(x, "-autostraight", StringComparison.OrdinalIgnoreCase));
        readonly bool _autoSteer = Array.Exists(Environment.GetCommandLineArgs(), x => string.Equals(x, "-autosteer", StringComparison.OrdinalIgnoreCase));
        readonly List<(float at, int slot, string actor)> _levAt = ArgLevAt();

        static List<(float, int, string)> ArgLevAt()
        {
            var r = new List<(float, int, string)>();
            if (Arg(Environment.GetCommandLineArgs(), "-levat") is string s)
                foreach (var part in s.Split(','))
                {
                    var kv = part.Split(':');
                    if (kv.Length == 3 && float.TryParse(kv[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var t) && int.TryParse(kv[1], out var slot))
                        r.Add((t, slot, kv[2]));
                }
            return r;
        }

        static GamepadState AutoSteerState(int pad)
        {
            // back, right, forward, left, 1.5 s each: a levitated block is steered both ways; a walker goes round a
            // small square and stays where he is (no drift into a wall or a lesson trigger)
            float phase = (Time.unscaledTime + 0.6f * pad) % 6f;
            var stick = phase < 1.5f ? new Vector2(0f, -1f) : phase < 3f ? new Vector2(1f, 0f) : phase < 4.5f ? new Vector2(0f, 1f) : new Vector2(-1f, 0f);
            return new GamepadState { leftStick = stick };
        }

        void AutoLevitate()
        {
            if (_levAt.Count == 0 || Session == null || Session.Role == NetRole.Client || Session.HPSim == null) return;
            float now = Time.unscaledTime;
            for (int i = _levAt.Count - 1; i >= 0; i--)
            {
                if (now < _levAt[i].at) continue;
                var (_, slot, name) = _levAt[i];
                _levAt.RemoveAt(i);
                var w = Session.HPSim.World;
                bool done = false;
                w.TickTimer = (_, _) =>
                {
                    if (done) return;   // called after every actor of the tick: once only
                    done = true;
                    w.TickTimer = null;
                    var h = Session?.HPSim?.Host.PawnOf(slot) as HP.Game.HP1.HPBase.baseHarry;
                    var prop = w.FindActor(name) as HP.Game.HP1.HPBase.baseProps;
                    if (h == null || prop == null) { Debug.LogWarning($"[GameApp] -levat: no slot {slot} Harry or no prop {name}"); return; }
                    PlaceFacing(w, h, prop, 160f);
                    var spell = w.SpawnActor(typeof(HP.Game.HP1.HPBase.SPELLLEV), h, HP.Sim.Name.None, prop.Location + new HP.Sim.Vector(0f, 0f, 300f), default, h);
                    bool hit = spell is HP.Game.HP1.HPBase.baseSpell bs && prop.TakeSpellEffect(bs);
                    if (spell != null && !spell.bDeleteMe) spell.Destroy();
                    Debug.Log($"[GameApp] -levat: slot {slot} ({h.ObjectName}) Wingardium on {name}: hit={hit} caster={prop.LevCaster?.ObjectName}");
                };
            }
        }

        /// <summary>Puts <paramref name="h"/> <paramref name="dist"/> from <paramref name="a"/>, facing it, with a clear line, his camera behind him.</summary>
        static void PlaceFacing(HP.Sim.World w, HP.Game.HP1.HPBase.baseHarry h, HP.Sim.Engine.Actor a, float dist)
        {
            var toH = h.Location - a.Location; toH.Z = 0f;
            int baseYaw = toH.SizeSquared() > 1f ? toH.Rotation().Yaw : 0;
            for (int k = 0; k < 8; k++)
            {
                var d = new HP.Sim.Rotator(0, baseYaw + k * 8192, 0).Vector();
                var spot = new HP.Sim.Vector(a.Location.X + d.X * dist, a.Location.Y + d.Y * dist, a.Location.Z + 40f);
                if (!w.FarMoveActor(h, spot, false, false) || h.Region.ZoneNumber == 0) continue;
                if (!h.FastTrace(a.Location, h.Location + new HP.Sim.Vector(0f, 0f, h.BaseEyeHeight))) continue;
                var r = new HP.Sim.Rotator(0, (a.Location - spot).Rotation().Yaw, 0);
                h.Rotation = h.ViewRotation = h.DesiredRotation = r;
                h.Velocity = h.Acceleration = HP.Sim.Vector.Zero;
                if (h.Cam != null && h.Cam.P == h)
                    w.FarMoveActor(h.Cam, new HP.Sim.Vector(spot.X + d.X * 200f, spot.Y + d.Y * 200f, spot.Z + 60f), false, true);
                return;
            }
        }

        void AppendCoopWingStatus(StringBuilder sb)
        {
            if (Session?.Options == null || Session.Poses == null) return;
            var parts = new List<string>();
            var ids = new List<int>();
            Session.Poses.CollectIds(ids);
            foreach (var id in ids.OrderBy(x => x))
                if (Session.Poses.TryGetPose(id, out var s) && string.Equals(s.ClassName, "WingardiumBlock", StringComparison.OrdinalIgnoreCase))
                    parts.Add($"{s.Name}:({s.X.ToString("0.0", CultureInfo.InvariantCulture)} {s.Y.ToString("0.0", CultureInfo.InvariantCulture)} {s.Z.ToString("0.0", CultureInfo.InvariantCulture)})");
            if (parts.Count > 0) sb.Append(",wb=").Append(string.Join("|", parts));
            if (Session.Role == NetRole.Client || Session.HPSim == null) return;
            var lev = new List<string>();
            foreach (var p in Session.HPSim.World.Actors)
                if (p is HP.Game.HP1.HPBase.baseProps bp && !bp.bDeleteMe && bp.bIsLevitating)
                    lev.Add($"{bp.ObjectName}:{(bp.LevCaster != null ? bp.LevCaster.PlayerIndex : -1)}:{bp.Dist.ToString("0.0", CultureInfo.InvariantCulture)}");
            sb.Append(",lev=").Append(lev.Count > 0 ? string.Join("|", lev) : "-");
        }
    }
}
