using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Sim.Tests;

/// <summary>
/// H2.13 follow-up (hp2story2): a test player that walks Harry along a route by input, as a player would — not the
/// original (test/automation tool, labelled like the lesson, duel and broom bots). Each tick it turns the camera with the
/// mouse (MouseX, closed loop on the camera's yaw: hgame.harry.PlayerMove sets DesiredRotation.Yaw from Cam.Rotation.Yaw
/// and runs along Harry's own rotation) toward the next waypoint and holds forward while roughly facing it; a waypoint is
/// reached within <see cref="Waypoint.Radius"/> (horizontal). Optional per waypoint: jump on the way (RightMouse), a wait
/// after reaching it, or a condition to wait for. While Harry has no control (a cut scene, a fall) it does nothing. A route
/// that makes no progress for <see cref="StuckTicks"/> ticks is reported stuck (the caller decides).
/// </summary>
internal sealed class Hp2Autopilot
{
    internal sealed class Waypoint
    {
        public Vector At;
        /// <summary>When set, At is an offset from this moving actor.</summary>
        public string Follow;
        public float Radius = 48f;
        public bool Jump;
        /// <summary>Optional condition for firing a buffered jump as the player continues toward the next waypoint.</summary>
        public Func<World, harry, bool> JumpWhen;
        /// <summary>Steer using forward and strafe together when a moving platform makes turning unreliable.</summary>
        public bool UseStrafe;
        /// <summary>On reaching it: hold the wand (aim) this many ticks and release (cast at what the cursor locks on).</summary>
        public int Cast;
        public string CastTarget;
        public bool CastIfPresent;
        /// <summary>Chooses the cast target when the cast starts (a moving creature); null skips the cast.</summary>
        public Func<World, harry, string> PickTarget;
        /// <summary>Aim the cast from the camera's position rather than its pivot (low, flat targets).</summary>
        public bool AimFromCamera;
        public int WaitAfter;
        public Func<World, harry, bool> Until;
        /// <summary>Ends the waypoint as soon as this holds, wherever Harry is (a scene started by touch moves him).</summary>
        public Func<World, harry, bool> DoneWhen;
        public string Name;
        public override string ToString() => Name ?? FormattableString.Invariant($"({At.X:0},{At.Y:0},{At.Z:0})");
    }

    readonly List<Waypoint> _route;
    int _i, _wait = -1, _best = int.MaxValue, _since;
    int _jumpTicks, _castTicks, _camStill, _lastCamYaw;
    Func<World, harry, bool> _jumpWhen;
    string _castTarget;
    public int StuckTicks = 900;
    /// <summary>Position every 60 ticks in <see cref="Log"/> (env H213_TRACE=1).</summary>
    public bool Trace = Environment.GetEnvironmentVariable("H213_TRACE") == "1";
    /// <summary>Every tick from this one on (env H213_TRACE_FROM).</summary>
    public int TraceFrom = int.TryParse(Environment.GetEnvironmentVariable("H213_TRACE_FROM"), out var tf) ? tf : int.MaxValue;
    public bool Done => _i >= _route.Count;
    public bool Stuck { get; private set; }
    public readonly List<string> Log = new();
    public int Index => _i;

    public Hp2Autopilot(IEnumerable<Waypoint> route) { _route = route.ToList(); }

    public static Waypoint P(float x, float y, float z = 0f, float radius = 48f, bool jump = false, int wait = 0, string name = null, int cast = 0, string castTarget = null, bool strafe = false, bool castIfPresent = false) =>
        new() { At = new Vector(x, y, z), Radius = radius, Jump = jump, WaitAfter = wait, Name = name, Cast = cast, CastTarget = castTarget, UseStrafe = strafe, CastIfPresent = castIfPresent };

    static int Wrap(int yaw) { yaw &= 65535; return yaw > 32767 ? yaw - 65536 : yaw; }

    /// <summary>
    /// Test player for sneaking (Adv7): walk the points in order, waiting at each until the stretch to the next one looks
    /// clear — no watching student (HChar.bCouldWatchForHarry, not hunting) that would have it in view (within
    /// <paramref name="sight"/>, not behind it, a clear trace) where the student will be when Harry gets there, taking the
    /// student's current velocity. A player's judgement, not the original's code: the students' own sight rule
    /// (HChar.CanSeeHarry) still decides in play.
    /// </summary>
    public static IEnumerable<Waypoint> Sneak(string name, float sight, params (float x, float y)[] points)
    {
        for (int i = 0; i < points.Length; i++)
        {
            var next = i + 1 < points.Length ? points[i + 1] : ((float, float)?)null;
            yield return new Waypoint
            {
                At = new Vector(points[i].x, points[i].y, 0), Radius = 20, Name = $"{name} ({i + 1})",
                Until = next is (float nx, float ny) ? (w, h) => ClearToSneak(w, h, new Vector(nx, ny, h.Location.Z), sight) : null,
            };
        }
    }

    static bool ClearToSneak(World w, harry h, Vector to, float sight)
    {
        var from = h.Location;
        float len = (to - from).Size();
        int n = Math.Max(1, (int)(len / 60f));
        foreach (var s in w.AllActors<HChar>())
        {
            if (!s.bCouldWatchForHarry || s.bDeleteMe) continue;
            for (int k = 0; k <= n + 3; k++)
            {
                // a sample on the stretch (and three more seconds standing at its end), and where the student will be then
                float f = Math.Min(1f, k / (float)n);
                var p = from + (to - from) * f;
                float t = len * f / 210f + Math.Max(0, k - n);
                var at = s.Location + s.Velocity * t;
                var v = p - at;
                if (v.Size() > sight) continue;
                var flat = new Vector(v.X, v.Y, 0);
                if (flat.Size() > 1f && Vector.Dot(flat * (1f / flat.Size()), s.Rotation.Vector()) < -0.7f && s.Velocity.Size() > 1f) continue;
                if (!s.FastTrace(p, at)) continue;
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Test player: stand at (x, y) and cast at the named pixies (Rictusempra, the spell the cursor picks for them) whenever
    /// one is open to it within <paramref name="range"/>, nearest first, at most <paramref name="rounds"/> casts. Each wait
    /// for a target ends after <paramref name="maxWait"/> ticks or once every named pixie is stunned or gone.
    /// </summary>
    public static IEnumerable<Waypoint> FightPixies(float x, float y, string name, string[] pixies, int rounds, float range = 700f, int hold = 40, int maxWait = 600)
    {
        static bool Alive(World w, string n) => w.FindActor(n) is CornishPixie { bDeleteMe: false, bStunned: false };
        string Pick(World w, harry h) => pixies
            .Select(n => w.FindActor(n) as CornishPixie)
            .Where(p => p is { bDeleteMe: false, bStunned: false } && p.eVulnerableToSpell == ESpellType.SPELL_Rictusempra && (p.Location - h.Location).Size() < range)
            .OrderBy(p => (p.Location - h.Location).Size())
            .Select(p => p.ObjectName.ToString()).FirstOrDefault();
        for (int i = 0; i < rounds; i++)
        {
            int waited = 0;
            yield return new Waypoint
            {
                At = new Vector(x, y, 0), Radius = 30, Name = $"{name}: wait for a pixie ({i + 1})",
                Until = (w, h) => ++waited > maxWait || !pixies.Any(n => Alive(w, n)) || Pick(w, h) != null,
            };
            yield return new Waypoint
            {
                At = new Vector(x, y, 0), Radius = 30, Name = $"{name}: cast ({i + 1})", Cast = hold, WaitAfter = 8,
                PickTarget = Pick, CastIfPresent = true, UseStrafe = true,
            };
        }
    }

    /// <summary>
    /// Test player for fights with named foes other than pixies (spiders, crabs): from x,y wait for a foe still up
    /// (<paramref name="up"/>) within <paramref name="range"/>, then charge and cast at the nearest one (its own
    /// vulnerability); <paramref name="rounds"/> casts at most, done early once none is up.
    /// </summary>
    public static IEnumerable<Waypoint> FightFoes(float x, float y, string name, string[] foes, Func<Actor, bool> up, int rounds, float range = 700f, int hold = 40, int maxWait = 600)
    {
        bool Alive(World w, string n) => w.FindActor(n) is { bDeleteMe: false } a && up(a);
        string Pick(World w, harry h) => foes
            .Select(n => w.FindActor(n))
            .Where(a => a is { bDeleteMe: false } && up(a) && a.eVulnerableToSpell != ESpellType.SPELL_None && (a.Location - h.Location).Size() < range)
            .OrderBy(a => (a.Location - h.Location).Size())
            .Select(a => a.ObjectName.ToString()).FirstOrDefault();
        for (int i = 0; i < rounds; i++)
        {
            int waited = 0;
            yield return new Waypoint
            {
                At = new Vector(x, y, 0), Radius = 30, Name = $"{name}: wait for a foe ({i + 1})",
                Until = (w, h) => ++waited > maxWait || !foes.Any(n => Alive(w, n)) || Pick(w, h) != null,
            };
            yield return new Waypoint
            {
                At = new Vector(x, y, 0), Radius = 30, Name = $"{name}: cast ({i + 1})", Cast = hold, WaitAfter = 8,
                PickTarget = Pick, CastIfPresent = true, UseStrafe = true,
            };
        }
    }

    /// <summary>Diagnostics: the place and state of the actors named in env H213_WATCH (comma separated) for the trace.</summary>
    static readonly string[] _watch = (Environment.GetEnvironmentVariable("H213_WATCH") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
    static string Watch(World w) => string.Concat(_watch.Select(n => w.FindActor(n) is Actor a
        ? FormattableString.Invariant($" | {n} ({a.Location.X:0},{a.Location.Y:0},{a.Location.Z:0}) {a.GetStateName()}{(a.bDeleteMe ? " deleted" : "")}{(a.eVulnerableToSpell != ESpellType.SPELL_None ? " v" + a.eVulnerableToSpell : "")}{(Environment.GetEnvironmentVariable("H213_WATCHF") is string wf && wf.Length > 0 ? " " + string.Join(" ", wf.Split('+').Select(f => f + "=" + (a.GetType().GetField(f)?.GetValue(a) ?? a.GetType().GetProperty(f)?.GetValue(a)))) : "")}{(Environment.GetEnvironmentVariable("H213_WATCHCOL") == "1" ? $" col {a.bCollideActors}/{a.bBlockActors}/{a.bBlockPlayers}/{a.bCollideWorld} r {a.CollisionRadius} h {a.CollisionHeight} phys {a.Physics}" : "")}")
        : $" | {n} none"));

    /// <summary>The input for this tick (adds to <paramref name="din"/>); false when the route is done or Harry has no control.</summary>
    public bool Think(World w, harry h, int t, ref DeviceInput din)
    {
        if (Done || h == null) return false;
        if (Trace && (t % 60 == 0 || t >= TraceFrom)) Log.Add(FormattableString.Invariant($"{t}: at ({h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}) yaw {h.Rotation.Yaw & 65535} hp {h.GetHealthCount()} gs {h.GroundSpeed:0} acc {h.Acceleration.Size():0} cam {(h.Cam?.Rotation.Yaw ?? 0) & 65535} {h.GetStateName()} {h.Physics}{(t >= TraceFrom ? $" zone {h.Region.Zone?.ObjectName} g {h.Region.Zone?.ZoneGravity} zv {h.Region.Zone?.ZoneVelocity} vel {h.Velocity}" : "")} {h.Cam?.GetStateName()}{(h.GetStateName().ToString().StartsWith("Mount") ? $" anim {h.AnimSequence} {h.AnimFrame:0.00} rate {h.AnimRate:0.00}" : "")}{(h.SpellCursor?.aCurrentTarget != null ? " lock " + h.SpellCursor.aCurrentTarget.ObjectName : "")}{(_castTicks > 0 && h.Cam != null && h.SpellCursor != null ? $" pitch {h.Cam.Rotation.Pitch & 65535} camAt ({h.Cam.Location.X:0},{h.Cam.Location.Y:0},{h.Cam.Location.Z:0}) los ({h.SpellCursor.vLOS_End.X:0},{h.SpellCursor.vLOS_End.Y:0},{h.SpellCursor.vLOS_End.Z:0}) poss {h.SpellCursor.aPossibleTarget?.ObjectName} {h.SpellCursor.GetStateName()}" : "")}{(h.CutNotifyActor != null ? " cut " + h.CutNotifyActor.ObjectName : "")}{(h.bKeepStationary || h.bLockOutForward || h.BossTarget != null || h.bFixedFaceDirection ? $" stat {h.bKeepStationary} lockF {h.bLockOutForward} boss {h.BossTarget?.ObjectName} fixed {h.bFixedFaceDirection}" : "")} → {_route[Math.Min(_i, _route.Count - 1)]}{Watch(w)}"));
        if (h.GetStateName().ToString() != "PlayerWalking" || h.CutNotifyActor != null) return false;
        var wp = _route[_i];
        if (_wait >= 0)
        {
            if (_castTicks > 0)
            {
                // Aim the cursor while holding the cast input. Waypoints without a named target use the approach direction.
                if (_castTarget != null && h.Cam?.CamTarget is Actor pivot)
                {
                    var target = w.FindActor(_castTarget);
                    if (target == null)
                    {
                        if (!wp.CastIfPresent) throw new InvalidOperationException($"Missing cast target {_castTarget}");
                        _castTicks = 0;
                        return true;
                    }
                    // the cursor's line runs from the camera along its view: a low, flat target close by (a Spongify
                    // pad) is aimed from the camera itself (opt-in, AimFromCamera)
                    var aim = (target.Location - (wp.AimFromCamera ? h.Cam.Location : pivot.Location)).Rotation();
                    din.MouseX = Math.Clamp(Wrap(aim.Yaw - h.Cam.Rotation.Yaw) / 150f, -60f, 60f);
                    din.MouseY = Math.Clamp(Wrap(aim.Pitch - h.Cam.Rotation.Pitch) / 150f, -60f, 60f) * (h.bInvertMouse ? -1f : 1f);
                }
                if (--_castTicks > 0) { din.Buttons |= DeviceButtons.AltFire; if (_castTicks == wp.Cast) din.Pressed |= DeviceButtons.AltFire; }
                else Log.Add($"{t}: cast released at {wp}");
                return true;
            }
            if (_wait > 0) { _wait--; return true; }
            if (wp.Until != null && !wp.Until(w, h)) return true;
            _wait = -1;
            Log.Add($"{t}: reached {wp}");
            _i++; _best = int.MaxValue; _since = 0;
            if (Done) return false;
            wp = _route[_i];
        }
        // a waypoint that ends on an event (a scene started by touch) rather than on arrival
        if (wp.DoneWhen != null && wp.DoneWhen(w, h))
        {
            Log.Add($"{t}: reached {wp}");
            _i++; _best = int.MaxValue; _since = 0;
            if (Done) return false;
            wp = _route[_i];
        }
        Vector at = wp.Follow == null ? wp.At : w.FindActor(wp.Follow).Location + wp.At;
        float dx = at.X - h.Location.X, dy = at.Y - h.Location.Y;
        float d = MathF.Sqrt(dx * dx + dy * dy);
        // a waypoint that waits (a condition, a pause, a cast) is reached standing, not flying over it
        bool stops = wp.WaitAfter > 0 || wp.Until != null || wp.Cast > 0;
        if (d <= wp.Radius && (!stops || h.Physics == EPhysics.PHYS_Walking))
        {
            // a jump waypoint: the running jump is pressed on reaching it (the take-off spot)
            if (wp.Jump) { _jumpTicks = 12; _jumpWhen = wp.JumpWhen; Log.Add($"{t}: take-off at {wp} ({h.Physics})"); }
            if (wp.Cast > 0)
            {
                _castTarget = wp.PickTarget != null ? wp.PickTarget(w, h) : wp.CastTarget;
                if (wp.PickTarget == null || _castTarget != null) { _castTicks = wp.Cast + 1; Log.Add($"{t}: cast at {wp}{(wp.PickTarget != null ? " at " + _castTarget : "")}"); }
            }
            if (wp.WaitAfter > 0 || wp.Until != null || wp.Cast > 0) { _wait = wp.WaitAfter; return true; }
            // passed on the run: steer at the next waypoint in this tick (no stop between waypoints)
            Log.Add($"{t}: reached {wp}");
            _i++; _best = int.MaxValue; _since = 0;
            if (Done) return false;
            wp = _route[_i];
            at = wp.Follow == null ? wp.At : w.FindActor(wp.Follow).Location + wp.At;
            dx = at.X - h.Location.X; dy = at.Y - h.Location.Y;
            d = MathF.Sqrt(dx * dx + dy * dy);
        }
        // pressed on the first tick of the take-off window that Harry walks (a slope's step can make him fall for a tick)
        if (_jumpTicks > 0)
        {
            _jumpTicks--;
            if (h.Physics == EPhysics.PHYS_Walking && (_jumpWhen == null || _jumpWhen(w, h)))
            {
                _jumpTicks = 0;
                din.Buttons |= DeviceButtons.Jump;
                din.Pressed |= DeviceButtons.Jump;
                Log.Add($"{t}: jump");
            }
        }
        int dist = (int)d;
        if (dist < _best - 8) { _best = dist; _since = 0; }
        else if (++_since > StuckTicks && !Stuck) { Stuck = true; Log.Add($"{t}: stuck before {wp} at ({h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}), {dist} uu away"); }
        int want = (int)(MathF.Atan2(dy, dx) * 32768f / MathF.PI);
        int cy = h.Cam != null ? h.Cam.Rotation.Yaw : 0;
        // the camera does not follow the mouse (after the boulder chase the standard camera came back with no turning):
        // 60 ticks of a turn asked for and no change → move along Harry's own axes as with another camera
        if (Math.Abs(Wrap(want - cy)) > 1500 && cy == _lastCamYaw) _camStill++; else _camStill = 0;
        _lastCamYaw = cy;
        if (wp.UseStrafe || h.Cam != null && (h.Cam.GetStateName().ToString() != "StateStandardCam" || _camStill > 60))
        {
            // Move along world direction using forward/strafe along Harry's own axes, even if the camera has not turned.
            float a = Wrap(want - h.Rotation.Yaw) * MathF.PI / 32768f;
            float fx = MathF.Cos(a), fy = MathF.Sin(a), m = MathF.Max(MathF.Abs(fx), MathF.Abs(fy));
            din.aForward = fx / m; din.aStrafe = fy / m;
            return true;
        }
        int camYaw = h.Cam != null ? h.Cam.Rotation.Yaw : h.Rotation.Yaw;
        int err = Wrap(want - camYaw);
        din.MouseX = Math.Clamp(err / 150f, -60f, 60f);
        int herr = Wrap(want - h.Rotation.Yaw);
        if (Math.Abs(herr) < 3000) din.aForward = 1f;
        // Harry turns to the camera's yaw only while he moves (harry.PlayerMove): with the camera on the target and Harry
        // still facing away (a sharp turn from a standstill), a light touch of forward turns him without a run-up
        else if (Math.Abs(err) < 1500) din.aForward = 0.15f;
        // a sidestep out of a snag (a corner, a step too high): strafe and jump for a moment after 120 ticks without progress
        if (_since > 120 && _since % 240 < 30) { din.aStrafe = (_since / 240) % 2 == 0 ? 1f : -1f; if (_since % 240 == 5) { din.Buttons |= DeviceButtons.Jump; din.Pressed |= DeviceButtons.Jump; } }
        return true;
    }
}
