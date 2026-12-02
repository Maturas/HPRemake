using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using static HP.Sim.Tests.Hp2Autopilot;
using static HP.Sim.Tests.Hp2StoryRunner;

namespace HP.Sim.Tests;

/// <summary>H2.13 §32: the Basilisk fight (Adv12Chamber) by player input, damage on — no console BeatBoss.</summary>
[Collection(nameof(H213StoryAlone))]
public class H213BasiliskTests
{
    readonly ITestOutputHelper _output;
    public H213BasiliskTests(ITestOutputHelper output) { _output = output; }

    internal static Dictionary<string, object> EntryTravel()
    {
        var h = new harry();
        foreach (var spell in new[] { typeof(spellAlohomora), typeof(spellFlipendo), typeof(spellLumos), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo), typeof(spellSpongify) })
            h.AddToSpellBook(spell);
        return new Dictionary<string, object>
        {
            ["CurrentGameState"] = "GSTATE170",
            ["PreviousLevelName"] = "Adv11bSecrets",
            [nameof(harry.SpellBook)] = h.SpellBook,
        };
    }

    [SkippableFact]
    public void BasiliskDefeatedByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        var bot = new BasiliskBot();
        run.Play("Adv12Chamber", EntryTravel(), (_, _, _, _) => Beats(bot), maxLegs: 1,
            legBudget: int.TryParse(Environment.GetEnvironmentVariable("H213_BUDGET"), out var b) ? b : 40000);

        _output.WriteLine(run.Log.ToString());
        foreach (var l in bot.Log) _output.WriteLine(l);
        var leg = Assert.Single(run.Legs);
        Assert.DoesNotContain(leg.Notes, line => line.Contains("LoadGame reload requested"));
        Assert.Empty(leg.NewUnported);
        Assert.Equal("GSTATE180", leg.GsOut);
        Assert.Contains("Grandstaircase_hub", leg.Travel, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The serpent heads' fireballs cross the corridor in six lanes (the heads at x −2495, −2302, −2105, −1600, −1408,
    /// −1216, both walls, about every 0.5 s, 500 uu/s). Test player: stop short of each lane and cross just after a fireball
    /// in it has passed the middle (the next one cannot reach the middle before Harry is through).
    /// </summary>
    static IEnumerable<Waypoint> SerpentLanes()
    {
        foreach (float lane in new[] { -2495f, -2302f, -2105f, -1600f, -1408f, -1216f })
        {
            yield return new Waypoint
            {
                At = new Vector(lane - 62f, 0, 0), Radius = 10, Name = $"wait at the serpent lane {lane:0}",
                Until = (w, _) => w.AllActors<spellSnakeHeadFire>().Any(f => !f.bDeleteMe && Math.Abs(f.Location.X - lane) < 50f
                    && Math.Abs(f.Location.Y) is >= 30f and <= 160f && Math.Sign(f.Velocity.Y) == Math.Sign(f.Location.Y)),
            };
            yield return P(lane + 62f, 0, radius: 14);
        }
    }

    internal static List<Beat> Beats(BasiliskBot bot) => new()
    {
        // From the entrance corridor into the chamber: CutScene1 (17150BasiliskIntroV2, bump, r 650) gives Harry the sword.
        Walk("the corridor into the Chamber", new[]
        {
            P(-3000, 0, radius: 30),
        }.Concat(SerpentLanes()).Concat(new[]
        {
            P(-1000, 0, radius: 30),
            new Waypoint { At = new Vector(100, 0, 0), Radius = 30, Name = "walk into the Basilisk's chamber", DoneWhen = (w, _) => !w.FindActor("CutScene1").IsInState("Idle") },
        }).ToArray()),
        new Beat { Text = "fight the Basilisk", Bot = bot.Think },
    };

    /// <summary>
    /// Test player for the Basilisk (not the original; labelled like the duel bot): keeps the sword charging (AltFire held)
    /// and lets go of a charged shot only while the Basilisk warms up to strike (stateAttack, the first two attempts; from
    /// a hole stateAttackFromHole / stateAttack_2_) — a hit then makes its strike miss — or while it spits from out of
    /// reach. Harry stands still.
    /// </summary>
    internal sealed class BasiliskBot
    {
        public readonly List<string> Log = new();
        public Vector Spot = Environment.GetEnvironmentVariable("H213_BASIL_SPOT") is string sp && sp.Split(',') is { Length: 2 } xy
            ? new Vector(float.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture), 0f)
            : new Vector(-306f, -83f, 0f);
        public bool Trace =Environment.GetEnvironmentVariable("H213_TRACE") == "1";
        static int Wrap(int yaw) { yaw &= 65535; return yaw > 32767 ? yaw - 65536 : yaw; }
        int _hold, _cooldown;
        string _last;
        int _lastHealth = -1;
        Actor _reported;

        public bool Think(World w, harry h, int t, ref DeviceInput din)
        {
            if (w.FindActor("Basilisk1") is not Basilisk b) return false;
            string s = b.GetStateName().ToString();
            if (s != _last || b.Health != _lastHealth) { Log.Add($"{t}: basilisk {s} health {b.Health} timer {b.AttackTimer:0.00} harry {h.GetHealthCount()} at ({h.Location.X:0},{h.Location.Y:0}) diff {h.Difficulty} charge {(h.Weapon as baseWand)?.fSwordFXTime:0.00} aiming {h.bIsAiming} cam {h.Cam?.Rotation.Yaw & 65535}/{h.Cam?.Rotation.Pitch & 65535} hole {b.aLastHole?.ObjectName}"); _last = s; _lastHealth = b.Health; }
            if (h.GetStateName().ToString() != "PlayerWalking" || h.CutNotifyActor != null || !h.bHarryUsingSword) { _hold = 0; return false; }
            // the second battle has no lock-on: the sword fires along the view, so keep the view on the head
            if (b.bDidFirstBattle && w.AllActors<GenericColObj>().Where(c => !c.bDeleteMe && c.Owner == b).OrderByDescending(c => c.Location.Z).FirstOrDefault() is { } head && h.Cam != null && !b.bHidden)
            {
                var aim = (head.Location - h.Cam.Location).Rotation();
                din.MouseX = Math.Clamp(Wrap(aim.Yaw - h.Cam.Rotation.Yaw) / 150f, -60f, 60f);
                din.MouseY = Math.Clamp(Wrap(aim.Pitch - h.Cam.Rotation.Pitch) / 150f, -60f, 60f) * (h.bInvertMouse ? -1f : 1f);
            }
            if (Trace && b.bDidFirstBattle && !b.bHidden && t % 30 == 0)
                Log.Add($"{t}:   colobjs " + string.Join(", ", w.AllActors<GenericColObj>().Where(c => !c.bDeleteMe && c.Owner == b)
                    .Select(c => $"{c.ObjectName}({c.Location.X:0},{c.Location.Y:0},{c.Location.Z:0}) r{c.CollisionRadius:0} col {c.bCollideActors}")));
            if (Trace && (h.Weapon as baseWand)?.LastCastedSpell is spellSwordFire gone && gone.bDeleteMe && gone != _reported)
            {
                _reported = gone;
                Log.Add($"{t}:   fire gone at ({gone.Location.X:0},{gone.Location.Y:0},{gone.Location.Z:0}); near: " + string.Join(", ", w.Actors
                    .Where(x => x != null && !x.bDeleteMe && x.bCollideActors && x != gone && (x.Location - gone.Location).Size() < x.CollisionRadius + 60f)
                    .Select(x => $"{x.ObjectName}({x.GetType().Name} r{x.CollisionRadius:0} blockA {x.bBlockActors} blockP {x.bBlockPlayers})")));
            }
            if (Trace && (h.Weapon as baseWand)?.LastCastedSpell is spellSwordFire sf && !sf.bDeleteMe && t % 4 == 0 && b._BasiliskHeadColObj is { } hd)
                Log.Add($"{t}:   fire at ({sf.Location.X:0},{sf.Location.Y:0},{sf.Location.Z:0}) head ({hd.Location.X:0},{hd.Location.Y:0},{hd.Location.Z:0}) {sf.GetStateName()} hidden {b.bHidden} idle {b.bIdleState}");
            // second battle: stand where the Basilisk's head, not its body, faces Harry when it comes out
            if (b.bDidFirstBattle)
            {
                var spot = Spot;
                float dx = spot.X - h.Location.X, dy = spot.Y - h.Location.Y;
                if (dx * dx + dy * dy > 30f * 30f)
                {
                    int want = (int)(MathF.Atan2(dy, dx) * 32768f / MathF.PI);
                    float a = Wrap(want - h.Rotation.Yaw) * MathF.PI / 32768f;
                    float fx = MathF.Cos(a), fy = MathF.Sin(a), m = MathF.Max(MathF.Abs(fx), MathF.Abs(fy));
                    din.aForward = fx / m; din.aStrafe = fy / m;
                }
            }
            if (_cooldown > 0) { _cooldown--; return true; }
            var wand = h.Weapon as baseWand;
            bool charged = wand != null && wand.fSwordFXTime >= wand.fSwordFXTimeSpan;
            // the fire takes about 40 ticks to reach the Basilisk: let go just before the warm-up (stateAttack) starts so
            // it lands during it (a hit while waiting would make the strike aim true)
            float lead = float.TryParse(Environment.GetEnvironmentVariable("H213_BASIL_LEAD"), out var l) ? l : 0.55f;
            bool open = (s == "stateWait1" && b.AttackTimer <= lead && b.AttackTimer > 0f)
                || s is "stateAttackFromHole" or "stateAcidSpit1" or "stateAcidSpit";
            if (_hold > 0 && charged && open)
            {
                Log.Add($"{t}: fire at the Basilisk ({s}) aiming {h.bIsAiming}");
                _hold = 0;
                _cooldown = 40;
                return true;   // AltFire released this tick
            }
            din.Buttons |= DeviceButtons.AltFire;
            // a press while the last cast's animation still plays is lost: press again until Harry aims
            if (_hold++ == 0 || !h.bIsAiming) din.Pressed |= DeviceButtons.AltFire;
            return true;
        }
    }
}
