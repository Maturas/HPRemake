using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.Automation
{
    /// <summary>
    /// Automation (not the original; H3.11): a test player that walks the controlled HP3 hero along waypoints by input, as
    /// a player would — the HP3 counterpart of the HP2 sim's Hp2Autopilot. HP3 heroes move along the camera's axes
    /// (KWHeroController.PlayerWalking), so each tick the camera is turned toward the next waypoint with the turn axis and
    /// the hero is moved with forward/strafe in the camera's frame toward it. Optional per waypoint: a jump on reaching it
    /// (take-off spot), a pause, a condition to wait for, or a condition that ends it wherever the hero is (a scene started
    /// by touch moves him). While the hero has no control (a cut scene, a climb) it gives no input. A route that makes no
    /// progress for <see cref="StuckTicks"/> ticks is reported <see cref="Stuck"/> (the caller decides).
    /// </summary>
    public sealed class Hp3Autopilot
    {
        public sealed class Waypoint
        {
            public Vector At;
            public float Radius = 32f;
            /// <summary>Press jump on reaching it (and keep running toward the next one).</summary>
            public bool Jump;
            /// <summary>Hold forward into the next waypoint without turning (a ledge: the mount needs the hero facing it).</summary>
            public int WaitAfter;
            public Func<bool> Until;
            /// <summary>Ends the waypoint as soon as this holds, wherever the hero is.</summary>
            public Func<bool> DoneWhen;
            public string Name;
            public override string ToString() => Name ?? FormattableString.Invariant($"({At.X:0},{At.Y:0},{At.Z:0})");
        }

        public static Waypoint P(float x, float y, float radius = 32f, bool jump = false, int wait = 0, string name = null) =>
            new Waypoint { At = new Vector(x, y, 0f), Radius = radius, Jump = jump, WaitAfter = wait, Name = name };

        readonly World w;
        readonly List<Waypoint> _route;
        int _i, _wait = -1, _best = int.MaxValue, _since, _jumpTicks;
        public int StuckTicks = 600;
        public bool Done => _i >= _route.Count;
        public bool Stuck { get; private set; }
        /// <summary>Snag side-steps taken (a route that needs them is not clean).</summary>
        public int Sidesteps { get; private set; }
        public readonly List<string> Log = new List<string>();
        public Waypoint Current => _i < _route.Count ? _route[_i] : null;

        public Hp3Autopilot(World world, IEnumerable<Waypoint> route) { w = world; _route = route.ToList(); }

        static int Wrap(int yaw) { yaw &= 65535; return yaw > 32767 ? yaw - 65536 : yaw; }

        void Next(string why)
        {
            Log.Add($"t{w.Level.TimeSeconds:0.0}: {why} {_route[_i]}");
            _i++; _best = int.MaxValue; _since = 0; _wait = -1;
        }

        /// <summary>The input for this tick; false (no input) when the route is done or the hero has no control.</summary>
        public bool Think(ref DeviceInput din) => Think(Hp3Game.GetHeroController(w), ref din);

        /// <summary>Drives a specific seat when a test runs with multiple local players.</summary>
        public bool Think(KWHeroController hc, ref DeviceInput din)
        {
            if (Done) return false;
            var p = hc?.Pawn;
            if (p == null || hc.Camera == null) return false;
            var wp = _route[_i];
            if (wp.DoneWhen != null && wp.DoneWhen()) { Next("done at"); return false; }
            if (KWCutScene.Playing(w) != null || hc.GetStateName().ToString() != "PlayerWalking") return false;
            if (p is KWPawn kp && kp.IsMounting()) return false;
            if (_wait >= 0)
            {
                if (_wait > 0) { _wait--; return true; }
                if (wp.Until != null && !wp.Until()) return true;
                Next("reached");
                if (Done) return false;
                wp = _route[_i];
            }
            float dx = wp.At.X - p.Location.X, dy = wp.At.Y - p.Location.Y;
            float d = MathF.Sqrt(dx * dx + dy * dy);
            if (d <= wp.Radius)
            {
                if (wp.Jump) { _jumpTicks = 12; Log.Add($"t{w.Level.TimeSeconds:0.0}: take-off at {wp} ({p.Physics})"); }
                if (wp.WaitAfter > 0 || wp.Until != null) { _wait = wp.WaitAfter; return true; }
                Next("reached");
                if (Done) return false;
                wp = _route[_i];
                dx = wp.At.X - p.Location.X; dy = wp.At.Y - p.Location.Y;
                d = MathF.Sqrt(dx * dx + dy * dy);
            }
            if (_jumpTicks > 0)
            {
                _jumpTicks--;
                if (p.Physics == EPhysics.PHYS_Walking)
                {
                    _jumpTicks = 0;
                    din.Buttons |= DeviceButtons.Jump;
                    din.Pressed |= DeviceButtons.Jump;
                    Log.Add($"t{w.Level.TimeSeconds:0.0}: jump at ({p.Location.X:0},{p.Location.Y:0},{p.Location.Z:0})");
                }
            }
            int dist = (int)d;
            if (dist < _best - 8) { _best = dist; _since = 0; }
            else if (++_since > StuckTicks && !Stuck)
            {
                Stuck = true;
                Log.Add(FormattableString.Invariant($"t{w.Level.TimeSeconds:0.0}: stuck before {wp} at ({p.Location.X:0},{p.Location.Y:0},{p.Location.Z:0}) {p.Physics} {p.GetStateName()}, {dist} uu away"));
            }
            // turn the camera toward the waypoint; move along the camera's axes toward it
            int want = (int)(MathF.Atan2(dy, dx) * 32768f / MathF.PI);
            int camYaw = hc.Camera.Rotation.Yaw;
            int err = Wrap(want - camYaw);
            din.aTurn = Math.Clamp(err / 4000f, -1f, 1f);
            float a = err * MathF.PI / 32768f;
            float fx = MathF.Cos(a), fy = MathF.Sin(a);
            float m = MathF.Max(MathF.Abs(fx), MathF.Abs(fy));
            din.aForward = fx / m;
            din.aStrafe = fy / m;
            // a sidestep out of a snag after 120 ticks without progress
            if (_since > 120 && _since % 240 < 30)
            {
                if (_since % 240 == 0) { Sidesteps++; Log.Add(FormattableString.Invariant($"t{w.Level.TimeSeconds:0.0}: side-step before {wp} at ({p.Location.X:0},{p.Location.Y:0},{p.Location.Z:0})")); }
                din.aStrafe = (_since / 240) % 2 == 0 ? 1f : -1f;
                if (_since % 240 == 5) { din.Buttons |= DeviceButtons.Jump; din.Pressed |= DeviceButtons.Jump; }
            }
            return true;
        }
    }
}
