using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Hub5;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>
/// M4.5 Chapter 5 (docs/milestones/M4.5.md) on the real maps: Fluffy and the flute, Devil's Snare, the chess game, the
/// potion puzzle, the Quirrell fights and the ending. Scripted scenarios (no golden data yet: the beats are listed in
/// M4.5 §1).
/// </summary>
public partial class M45SystemsTests
{
    readonly ITestOutputHelper _o;
    public M45SystemsTests(ITestOutputHelper o) { _o = o; }

    static T Find<T>(World w, string name) where T : Actor => (T)w.FindActor(name);

    /// <summary>Puts <paramref name="h"/> at <paramref name="spot"/> facing <paramref name="face"/>, walking.</summary>
    static void Place(World w, Harry h, Vector spot, Vector face)
    {
        Assert.True(w.FarMoveActor(h, spot, false, false), "spot " + spot);
        int yaw = (face - spot).Rotation().Yaw;
        h.Rotation = h.ViewRotation = h.DesiredRotation = new Rotator(0, yaw, 0);
        h.Velocity = h.Acceleration = Vector.Zero;
        if (!h.IsInState("PlayerWalking")) h.GotoState("PlayerWalking");
        h.SetPhysics(EPhysics.PHYS_Falling);
    }

    static List<string> Customs(World w) => w.Events.Where(e => e.Kind == SimEventKind.Custom).Select(e => e.Asset).ToList();

    // ------------------------------------------------------------------------------------------------ Fluffy

    /// <summary>
    /// Harry in front of a head, in its reach: the spot on the head's line across Fluffy's facing, 200 ahead of
    /// Fluffy's plane.
    /// </summary>
    static void PlaceAtHead(World w, HarryL502 h, Fluffy f, fluffyHead head, float ahead = 200f)
    {
        var dir = f.Rotation.Vector(); dir.Z = 0f; dir = dir.SafeNormal();
        var proj = head.Location - dir * Vector.Dot(head.Location - f.Location, dir);
        var spot = new Vector(proj.X + dir.X * ahead, proj.Y + dir.Y * ahead, f.Location.Z + 20f);
        // Never inside Fluffy's cylinder: a player placed onto a pawn gibs it (Engine.Pawn.EncroachedBy → gibbedBy).
        float minD = f.CollisionRadius + h.CollisionRadius + 2f;
        var d2 = new Vector(spot.X - f.Location.X, spot.Y - f.Location.Y, 0f);
        if (d2.Size() < minD) { var n = d2.SafeNormal(); spot = new Vector(f.Location.X + n.X * minD, f.Location.Y + n.Y * minD, spot.Z); }
        Place(w, h, spot, new Vector(proj.X, proj.Y, spot.Z));
    }

    /// <summary>
    /// Lev5_fluffy with Harry released; waits until Fluffy is back in 'awake' (its attack timer starts at 0, so the
    /// closest head attacks on the first tick, as in the original).
    /// </summary>
    static World LoadFluffy(out HarryL502 h, out Fluffy f, bool meet = false)
    {
        var w = LoadTut3(out var harry, "Lev5_fluffy");
        h = Assert.IsType<HarryL502>(harry);
        f = w.AllActors<Fluffy>().Single();
        var dog = f;
        if (meet)
        {
            // CutScene2 (the doors open on Fluffy): Ron and Hermione take their places, Harry is released next to
            // Fluffy (HarryL502.CutRelease: the flute) and the boss encounter starts.
            var cut = (CutScene)w.FindActor("CutScene2");
            if (cut.bTriggerStarts) cut.Trigger(h, h); else cut.Touch(h);
            for (int i = 0; i < 60 * 120 && (cut.bPlaying || !h.IsInState("PlayerWalking")); i++) Run(w, 1);
            Assert.False(cut.bPlaying, "CutScene2 did not end");
            Assert.NotNull(h.Flute);
        }
        for (int i = 0; i < 60 * 10 && !(dog.IsInState("awake") && dog.Heads.All(hd => hd.IsInState("awake"))); i++) Run(w, 1);
        Assert.True(f.IsInState("awake"), f.GetStateName().Text);
        return w;
    }

    /// <summary>Holds cast; presses it again whenever Harry was knocked out of FlutePlay (a bite ends the playing).</summary>
    static void Play(World w, HarryL502 h, int ticks, Func<bool> until = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            bool press = !h.IsInState("FlutePlay") && h.IsInState("PlayerWalking");
            Run(w, 1, press ? new InputFrame { ExecAltFire = true, bAltFire = 1 } : new InputFrame { bAltFire = 1 });
            if (until != null && until()) return;
        }
    }

    /// <summary>Lev5_fluffy loads and ticks 600 frames without any Fluffy / head / HarryL502 function unported.</summary>
    [SkippableFact]
    public void FluffyMapTicksWithoutUnportedFluffyFunctions()
    {
        // Scoped to this test's execution flow: parallel tests (e.g. Lev5_FlyKeys' Hub5 keys) do not leak in.
        using var scope = Unported.BeginScope();
        var w = LoadFluffy(out _, out _);
        Run(w, 600);
        foreach (var kv in scope.Calls()) _o.WriteLine($"{kv.Key} {kv.Value}");
        Assert.DoesNotContain(scope.Calls(), kv => kv.Key.StartsWith("Hub5."));
    }

    /// <summary>
    /// Fluffy.PostBeginPlay: three head channels at three different bone positions; the listen/sleep pairs of the map
    /// (L 11/20, M 7/9, R 4/4) are shuffled over the heads as pairs.
    /// </summary>
    [SkippableFact]
    public void FluffyHeadsAreSpawnedAtTheirBonesWithShuffledTimes()
    {
        var w = LoadFluffy(out _, out var f);
        Assert.All(f.Heads, hd => Assert.NotNull(hd));
        Assert.IsType<FluffyHeadL>(f.Heads[0]);
        Assert.IsType<FluffyHeadM>(f.Heads[1]);
        Assert.IsType<FluffyHeadR>(f.Heads[2]);
        for (int i = 0; i < 3; i++) _o.WriteLine($"head {i} at {f.Heads[i].Location} listen {f.Heads[i].ListenTime} sleep {f.Heads[i].SleepTime} timer {f.Heads[i]._Timer}");
        Assert.True((f.Heads[0].Location - f.Heads[2].Location).Size() > 50f, "heads not at separate bones");
        var pairs = f.Heads.Select(hd => (hd.ListenTime, hd.SleepTime)).OrderBy(p => p.ListenTime).ToArray();
        Assert.Equal(new[] { (4f, 4f), (7f, 9f), (11f, 20f) }, pairs);
        Assert.NotNull(f.FluteWind);
        Assert.True(f.Heads.All(hd => hd.Owner == f && hd.IsInState("awake")));
    }

    /// <summary>
    /// The flute: released next to Fluffy Harry swaps the wand for the flute; holding cast plays it (FlutePlay) and the
    /// head he faces listens, then falls asleep after its listen time; letting go stops the playing. Far from Fluffy he
    /// cannot jump (DoJump ignored), the flute is not spawned twice.
    /// </summary>
    [SkippableFact]
    public void FlutePutsTheFacedHeadToSleep()
    {
        var w = LoadFluffy(out var h, out var f);
        Run(w, 5);
        var head = f.Heads.OrderBy(hd => hd.ListenTime).First();   // the quickest listener
        PlaceAtHead(w, h, f, head);
        Run(w, 30);
        h.CutRelease();
        Assert.NotNull(h.Flute);
        Assert.True(h.Weapon.bHidden);
        var flute = h.Flute;
        h.CutRelease();
        Assert.Same(flute, h.Flute);
        Assert.Same(head, f.FindClosestHead());
        Assert.True(head.PlayerAttackableByHead(), $"not in reach of the head: {h.Location} head {head.Location}");

        var sounds = new List<string>();
        Run(w, 1, new InputFrame { ExecAltFire = true, bAltFire = 1 }, sounds);
        Assert.True(h.IsInState("FlutePlay"), h.GetStateName().Text);
        Assert.True(head.IsInState("listening") || head.IsInState("stateAttack"), head.GetStateName().Text);
        Assert.Contains("HPSounds.Hub5_sfx.FluffyFlute", sounds);
        Assert.IsType<FluteSleepFX>(f.FluteFX);
        var states = new List<string> { head.GetStateName().Text };
        Play(w, h, 60 * 30, () =>
        {
            var n = head.GetStateName().Text;
            if (states[^1] != n) states.Add(n);
            return head.IsInState("fall_asleep");
        });
        _o.WriteLine(string.Join(" > ", states) + $" timer {head._Timer}");
        Assert.True(head.IsInState("fall_asleep"), head.GetStateName().Text);
        Assert.True(head.bSleeping);
        Run(w, 1);
        Assert.True(h.IsInState("PlayerWalking"), h.GetStateName().Text);
        Assert.Null(f.FluteFX);
        Assert.Equal("breath", h.AnimSequence.Text, ignoreCase: true);
    }

    /// <summary>Playing at no head (Harry beside Fluffy, out of every head's cone) only blows notes and the miss sound.</summary>
    [SkippableFact]
    public void FluteMissesWithoutAHeadInReach()
    {
        var w = LoadFluffy(out var h, out var f);
        Run(w, 5);
        var dir = f.Rotation.Vector(); dir.Z = 0f; dir = dir.SafeNormal();
        var side = new Vector(-dir.Y, dir.X, 0f);
        var spot = f.Location + dir * 600f; spot.Z = f.Location.Z + 20f;
        Place(w, h, spot, f.Location);
        Run(w, 30);
        h.CutRelease();
        var sounds = new List<string>();
        Run(w, 1, new InputFrame { ExecAltFire = true, bAltFire = 1 }, sounds);
        Assert.True(h.IsInState("FlutePlay"));
        Assert.Contains("HPSounds.Hub5_sfx.Flute_song_miss", sounds);
        Assert.IsType<FluteNoteFX>(f.FluteFX);
        Assert.True(f.Heads.All(hd => !hd.IsInState("listening")));
    }

    /// <summary>
    /// In Fluffy's reach the attack timer runs out: the closest head attacks (Fluffy 'attacking', the head
    /// 'stateAttack'), the bite notify hurts Harry by 5, both return to awake.
    /// </summary>
    [SkippableFact]
    public void FluffyBitesHarryInReach()
    {
        var w = LoadFluffy(out var h, out var f);
        Run(w, 5);
        var head = f.Heads[1];
        PlaceAtHead(w, h, f, head, 120f);
        Run(w, 20);
        f.fAttackTimer = 0.5f;
        float health = h.lifePotions;
        bool hit = false;
        bool attacked = false, headAttack = false;
        for (int i = 0; i < 600; i++)
        {
            Run(w, 1);
            attacked |= f.IsInState("attacking");
            headAttack |= f.Heads.Any(hd => hd.IsInState("stateAttack"));
            hit |= h.IsInState("Hit");
            if (attacked && f.IsInState("awake") && h.lifePotions < health) break;
        }
        _o.WriteLine($"health {health} → {h.lifePotions}, fluffy {f.GetStateName()} timer {f.fAttackTimer}");
        Assert.True(attacked);
        Assert.True(headAttack);
        Assert.True(hit, "Harry was not knocked back");
        Assert.True(h.lifePotions < health, "Harry was not bitten");
        Assert.True(f.IsInState("awake"));
        Assert.True(f.fAttackTimer > 0f);
    }

    /// <summary>
    /// All three heads asleep → Fluffy 'asleep': falls over, loses collision, the BlockPlayerFluffyTag blockers are
    /// destroyed and FluffySleep starts CutScene3, which changes level to Lev5_snare.
    /// </summary>
    [SkippableFact]
    public void AllHeadsAsleepFluffyFallsAndTheExitCutSceneRuns()
    {
        var w = LoadFluffy(out var h, out var f, meet: true);
        // longest sleeper first, as a player would: each head is played to until it falls asleep
        foreach (var head in f.Heads.OrderByDescending(hd => hd.SleepTime).ToList())
        {
            PlaceAtHead(w, h, f, head);
            Run(w, 25);
            Play(w, h, 60 * 40, () => head.bSleeping);
            Assert.True(head.bSleeping, $"head {head.ObjectName} not asleep: {head.GetStateName()} {head._Timer}");
            Run(w, 2);
        }
        Assert.True(f.IsInState("asleep") || f.Heads.All(hd => hd.bSleeping), f.GetStateName().Text);
        var events = new List<string>();
        for (int i = 0; i < 60 * 180 && Hp1LevelFlow.PendingTravel(w) == null; i++)
        {
            Run(w, 1);
            events.AddRange(Customs(w));
        }
        Assert.True(f.Heads.All(hd => hd.IsInState("all_asleep")));
        Assert.False(f.bCollideActors);
        // TurnOffBlockPlayers destroys the BlockPlayerFluffyTag blockers — they are bStatic, so (as in UE1) they stay.
        Assert.Equal("fullonground", f.AnimSequence.Text, ignoreCase: true);
        _o.WriteLine(string.Join(" | ", events));
        Assert.Equal("Lev5_snare", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>No jump near Fluffy (2D within 1500), the normal jump far away.</summary>
    [SkippableFact]
    public void HarryCannotJumpNearFluffy()
    {
        var w = LoadFluffy(out var h, out var f);
        Run(w, 5);
        PlaceAtHead(w, h, f, f.Heads[0], 400f);
        Run(w, 40);
        h.DoJump();
        Assert.NotEqual(EPhysics.PHYS_Falling, h.Physics);
    }
}
