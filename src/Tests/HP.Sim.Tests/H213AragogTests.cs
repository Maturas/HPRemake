using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using static HP.Sim.Tests.Hp2Autopilot;
using static HP.Sim.Tests.Hp2StoryRunner;

namespace HP.Sim.Tests;

/// <summary>H2.13 §34: Aragog (Adv9Aragog) by player input, damage on — no console callstate.</summary>
[Collection(nameof(H213StoryAlone))]
public class H213AragogTests
{
    readonly ITestOutputHelper _output;
    public H213AragogTests(ITestOutputHelper output) { _output = output; }

    internal static Dictionary<string, object> EntryTravel()
    {
        var h = new harry();
        foreach (var spell in new[] { typeof(spellAlohomora), typeof(spellFlipendo), typeof(spellLumos), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo), typeof(spellSpongify) })
            h.AddToSpellBook(spell);
        return new Dictionary<string, object>
        {
            ["CurrentGameState"] = "GSTATE150",
            ["PreviousLevelName"] = "Adv8Forest",
            [nameof(harry.SpellBook)] = h.SpellBook,
        };
    }

    [SkippableFact]
    public void AragogDefeatedByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        var bot = new AragogBot();
        run.Play("Adv9Aragog", EntryTravel(), (_, _, _, _) => Beats(bot, int.TryParse(Environment.GetEnvironmentVariable("H213_POTIONS"), out var pn) ? pn : 3), maxLegs: 1,
            legBudget: int.TryParse(Environment.GetEnvironmentVariable("H213_BUDGET"), out var b) ? b : 30000);
        _output.WriteLine(run.Log.ToString());
        foreach (var l in bot.Log) _output.WriteLine(l);
        var leg = Assert.Single(run.Legs);
        Assert.DoesNotContain(leg.Notes, line => line.Contains("LoadGame reload requested"));
        Assert.Empty(leg.NewUnported);
        Assert.Equal("GSTATE160", leg.GsOut);
        Assert.Contains("Grandstaircase_hub", leg.Travel, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The fight's beats. With <paramref name="potions"/> Harry carries Wiggenweld potions (a player brings the
    /// ones brewed in the potion lessons; test provision, labelled) that harry.TakeDamage drinks by itself when he is low.</summary>
    internal static List<Beat> Beats(AragogBot bot, int potions = 0) => new()
    {
        Act($"carry {potions} Wiggenweld potions", (_, h) =>
        {
            if (potions > 0) h.managerStatus.GetStatusItem(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell)).IncrementCount(potions);
        }, now: true),
        new Beat { Text = "fight Aragog", Bot = bot.Think },
    };

    /// <summary>
    /// Test player for Aragog (not the original; labelled like the duel bot). Phase one: Diffindo each web anchor in turn
    /// (walking the ring to a spot in front of it), Rictusempra on any attendant spider that comes close. Phase two
    /// (Aragog down from his web, stateHarryHunting and after): keep Rictusempra charged on Aragog and let go while he is
    /// open to it (rearing up after a bite); side-step his charges.
    /// </summary>
    internal sealed class AragogBot
    {
        public readonly List<string> Log = new();
        static readonly Vector Centre = new(4600f, -2815f, 0f);
        static readonly Vector PhaseTwoSpot = new(4605f, -4000f, 0f);
        int _hold, _cooldown, _lastHp = -1;
        string _target, _lastState;
        readonly Dictionary<Actor, int> _skip = new();
        string _dodgeState;
        float _dodgeSide = 1f;
        Vector _dodgeFrom;
        float _spitSide = 1f;
        public bool Trace = Environment.GetEnvironmentVariable("H213_TRACE") == "1";
        static int Wrap(int yaw) { yaw &= 65535; return yaw > 32767 ? yaw - 65536 : yaw; }

        static bool AnchorUp(World w, int n) => w.FindActor("AragogWebAnchor" + n) is { } a && !a.bDeleteMe && a.eVulnerableToSpell == ESpellType.SPELL_Diffindo;

        public bool Think(World w, harry h, int t, ref DeviceInput din)
        {
            if (w.FindActor("Aragog0") is not Aragog ar) return false;
            string s = ar.GetStateName().ToString();
            if (s != _lastState || h.GetHealthCount() != _lastHp)
            {
                Log.Add($"{t}: aragog {s} health {ar.Health} harry {h.GetHealthCount()} at ({h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}) target {_target}");
                _lastState = s; _lastHp = h.GetHealthCount();
            }
            if (h.GetStateName().ToString() != "PlayerWalking" || h.CutNotifyActor != null) { _hold = 0; return false; }
            if (_cooldown > 0) { _cooldown--; return true; }

            // what to cast at: a spider close by, else an anchor still up, else Aragog
            Actor target = w.Actors.Where(x => x is HPawn p && !p.bDeleteMe && p != ar && p.eVulnerableToSpell == ESpellType.SPELL_Rictusempra
                    && x.GetType().Name.Contains("Spider") && (x.Location - h.Location).Size() < 320f && Math.Abs(x.Location.Z - h.Location.Z) < 60f && !_skip.ContainsKey(x))
                .OrderBy(x => (x.Location - h.Location).Size()).FirstOrDefault();
            int anchor = Enumerable.Range(0, 8).Where(n => !_skip.ContainsKey(w.FindActor("AragogWebAnchor" + n))).FirstOrDefault(n => AnchorUp(w, n), -1);
            Vector? stand = null;
            if (target == null && anchor >= 0)
            {
                target = w.FindActor("AragogWebAnchor" + anchor);
                var dir = target.Location - Centre; dir.Z = 0;
                dir = dir * (1f / dir.Size());
                stand = Centre + dir * 1150f;
            }
            // phase two: Aragog turns home when he gets 500 uu from it and bites only within 390 uu of himself, so Harry
            // stands 1,200 uu from the pit and casts when he comes out
            if (anchor < 0 && target == null) stand = PhaseTwoSpot;
            if (target == null) target = ar;
            if (target.ObjectName.ToString() != _target) { _target = target.ObjectName.ToString(); _hold = 0; }

            // walk to the spot in front of an anchor (strafe/forward on Harry's axes, as the walking test player)
            if (stand is Vector sp)
            {
                float dx = sp.X - h.Location.X, dy = sp.Y - h.Location.Y;
                if (dx * dx + dy * dy > 60f * 60f)
                {
                    int want = (int)(MathF.Atan2(dy, dx) * 32768f / MathF.PI);
                    float a = Wrap(want - h.Rotation.Yaw) * MathF.PI / 32768f;
                    float fx = MathF.Cos(a), fy = MathF.Sin(a), m = MathF.Max(MathF.Abs(fx), MathF.Abs(fy));
                    din.aForward = fx / m; din.aStrafe = fy / m;
                }
            }
            // aim at the target from the camera
            if (h.Cam != null)
            {
                var aim = (target.Location - h.Cam.Location).Rotation();
                din.MouseX = Math.Clamp(Wrap(aim.Yaw - h.Cam.Rotation.Yaw) / 150f, -60f, 60f);
                din.MouseY = Math.Clamp(Wrap(aim.Pitch - h.Cam.Rotation.Pitch) / 150f, -60f, 60f) * (h.bInvertMouse ? -1f : 1f);
            }
            // phase two: side-step his web spit (Harry faces Aragog, so strafing circles him)
            if (anchor < 0 && (s == "stateSpellAttack" || s == "stateShootSpell" && ar.AnimSequence.ToString() is not ("RearsUp" or "RearsUpLoop")))
            {
                // his web balls fan out sideways at Harry's distance (or follow him in a line): change the distance instead,
                // wand down (aiming slows Harry to a walk); away from him while there is room, else toward him
                var off = h.Location - Centre; off.Z = 0;
                float dist = off.Size();
                if (_dodgeState == null) { _dodgeSide = dist < 660f ? -1f : 1f; _dodgeFrom = h.Location; _spitSide = -_spitSide; }
                // between the pit's blocker (~460) and the wall (~820): turn round near either
                if (_dodgeSide > 0f && dist < 530f) _dodgeSide = -1f;
                else if (_dodgeSide < 0f && dist > 780f) _dodgeSide = 1f;
                _dodgeState = s;
                // the balls leave sticky webs (15 a touch) where they land: one step of 130 uu off the line, then stand
                var moved = h.Location - _dodgeFrom; moved.Z = 0;
                // and keep moving (a line of balls follows him) on a slant so as not to walk back over a web
                din.aForward = moved.Size() < 130f ? _dodgeSide : 0.4f * _dodgeSide;
                din.aStrafe = moved.Size() < 130f ? 0f : _spitSide;
                _hold = 0;
                return true;
            }
            else if (anchor < 0 && s == "stateBiteHarry" && ar.AnimSequence.ToString() == "PreAttack1")
            {
                // below half health he stomps 350 uu ahead to each side: back away, wand down
                din.aForward = -1f;
                din.aStrafe = 0f;
                _hold = 0;
                return true;
            }
            else if (anchor < 0 && (s is "statePhysicalAttack" or "stateMovetoAttack" || s == "stateBiteHarry" && ar.AnimSequence.ToString() == "Bite"))
            {
                // the bite lands 390 uu ahead of him along his facing when he started it: run sideways, wand down,
                // to the side with fewer sticky webs
                if (_dodgeState == null)
                {
                    var right = new Rotator(0, h.Rotation.Yaw + 16384, 0).Vector();
                    float webs(float side) => w.Actors.Where(x => x is AragogStickyWeb sw && !sw.bHidden && !sw.bDeleteMe)
                        .Sum(x => (x.Location - (h.Location + right * side * 200f)).Size() < 220f ? 1f : 0f);
                    _dodgeSide = webs(1f) <= webs(-1f) ? 1f : -1f;
                }
                _dodgeState = s;
                din.aForward = 0f;
                din.aStrafe = _dodgeSide;
                _hold = 0;
                if (Trace && t % 6 == 0) Log.Add($"{t}:   dodge {s} harry ({h.Location.X:0},{h.Location.Y:0}) aragog ({ar.Location.X:0},{ar.Location.Y:0}) yaw {ar.Rotation.Yaw & 65535} frame {ar.AnimFrame:0.00} {ar.AnimSequence}");
                return true;
            }
            else _dodgeState = null;
            bool locked = h.SpellCursor?.aCurrentTarget == target;
            // a target the cursor will not lock on (out of sight) is left alone for a while
            if (_hold > 150 && !locked && target != ar) { _skip[target] = t + 900; _hold = 0; din.Buttons &= ~DeviceButtons.AltFire; return true; }
            foreach (var k in _skip.Where(kv => kv.Value < t).Select(kv => kv.Key).ToList()) _skip.Remove(k);
            if (Trace && t % 60 == 0)
                Log.Add($"{t}:   at ({h.Location.X:0},{h.Location.Y:0}) target {target.ObjectName} ({target.Location.X:0},{target.Location.Y:0},{target.Location.Z:0}) hold {_hold} lock {h.SpellCursor?.aCurrentTarget?.ObjectName} poss {h.SpellCursor?.aPossibleTarget?.ObjectName} anchors {string.Concat(Enumerable.Range(0, 8).Select(n => AnchorUp(w, n) ? "1" : "0"))}");
            bool open = target != ar || ar.eVulnerableToSpell == ESpellType.SPELL_Rictusempra;
            if (_hold > 20 && locked && open)
            {
                Log.Add($"{t}: cast at {target.ObjectName}");
                _hold = 0;
                _cooldown = 30;
                return true;
            }
            din.Buttons |= DeviceButtons.AltFire;
            if (_hold++ == 0 || !h.bIsAiming) din.Pressed |= DeviceButtons.AltFire;
            return true;
        }
    }
}
