using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// O2 (hp2net): the co-op rules of docs/specs/coop-rules.md on HP2's own content — cut scenes hide and then place the
/// partners, level exits wait for the party, the duel and the potion mixing are player 1's (owner HD1/HD2), the party's
/// potions are shared, a partner's death reloads the level for everyone. Everything tested here is **not the original**
/// (HP2 has one player); the 1-player runs of the same maps are the goldens (H2*).
/// </summary>
public class Hp2CoopRulesTests
{
    readonly ITestOutputHelper _o;
    public Hp2CoopRulesTests(ITestOutputHelper o) { _o = o; }

    static Dictionary<string, object> Travel(string gstate, string from) => new() { ["CurrentGameState"] = gstate, ["PreviousLevelName"] = from };

    static bool InCut(H22FlowTests.Run r) => r.Host.PawnOf(0).CoopCutSceneRunning();

    /// <summary>
    /// Ch1Rictusempra's arrival scene (as golden ch1_crab, 3 players from the first tick): the partners are hidden and
    /// touch nothing for the whole scene, player 1 plays it exactly as alone (position on every tick), and when it ends
    /// both partners stand beside him, visible, walking.
    /// </summary>
    [SkippableFact]
    public void Ch1ArrivalHidesPartnersThenPlacesThemBesideHarry()
    {
        var travel = Travel("GSTATE030", "Grandstaircase_hub");
        var solo = new List<Vector>();
        H22FlowTests.Play("Ch1Rictusempra", travel, 2500, each: (r, t) => solo.Add(r.Host.PawnOf(0).Location));
        int hiddenTicks = 0, released = -1;
        var r3 = H22FlowTests.Play("Ch1Rictusempra", travel, 2500, players: 3, each: (r, t) =>
        {
            var lead = r.Host.PawnOf(0);
            Assert.True(lead.Location == solo[t], $"tick {t}: player 1 at {lead.Location}, alone {solo[t]}");
            if (InCut(r))
            {
                for (int s = 1; s < 3; s++)
                {
                    var p = r.Host.PawnOf(s);
                    Assert.True(p.bHidden && !p.bCollideActors && p.bCoopCutHidden, $"tick {t}: partner {s} not hidden");
                }
                hiddenTicks++;
            }
            else if (hiddenTicks > 0 && released < 0) released = t;
        });
        _o.WriteLine($"partners hidden {hiddenTicks} ticks, released at {released}");
        Assert.True(hiddenTicks > 1000, $"hidden {hiddenTicks}");
        Assert.True(released > 0);
        var h = r3.Host.PawnOf(0);
        for (int s = 1; s < 3; s++)
        {
            var p = r3.Host.PawnOf(s);
            Assert.False(p.bHidden);
            Assert.True(p.bCollideActors);
            Assert.True((p.Location - h.Location).Size2D() < 200f, $"partner {s} at {p.Location}, player 1 at {h.Location}");
            Assert.Equal("PlayerWalking", p.GetStateName().ToString());
        }
    }

    /// <summary>
    /// Entryhall_hub (from Transition, as golden hub_transition_a): after the arrival scenes player 1 stands in the
    /// first open level exit (TriggerChangeLevel9 → Adv3DungeonQuest; the front door's exit is behind its closed door)
    /// while his partner is across the hall: the exit is held and he is told he waits for the party; the partner walks
    /// up and the party travels at once. On the next level both arrive (hidden through an arrival scene if there is
    /// one) and walk side by side.
    /// </summary>
    [SkippableFact]
    public void HubExitWaitsForThePartyAndBothArriveOnTheNextHub()
    {
        var game = Unreal.Formats.Tests.TestData.RequireHP2();
        var t = H24TransitionTests.Leg("Transition", Travel("GSTATE010", "Grandstaircase_hub"), 40, 1300, null);
        Assert.Equal("Entryhall_hub", Hp2LevelFlow.MapOfUrl(t.Travel), StringComparer.OrdinalIgnoreCase);
        var travel = Hp2LevelFlow.CaptureTravel((PlayerPawn)t.Host.PawnOf(0), H22FlowTests.Registry(game));
        PlayerPawn guest = null;
        Vector guestStart = default;
        int heldTicks = 0, travelTick = 0;
        string exitName = null;
        var eh = H24TransitionTests.Leg("Entryhall_hub", travel, 1196, 3000, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [1197] = r => { Assert.True(r.Host.AddPlayer(1)); guest = r.Host.PawnOf(1); },
            [2300] = r =>
            {
                Assert.False(InCut(r), "the arrival scenes are over");
                Assert.Equal("PlayerWalking", guest.GetStateName().ToString());
                guestStart = guest.Location;
                var lead = r.Host.PawnOf(0);
                // player 1 put inside the first open exit (a spot that fits the world and overlaps the volume; the front
                // door's exit is behind its closed door here)
                Actor exit = null;
                foreach (var x in r.World.AllActors<TriggerChangeLevel>())
                    if (x.IsInState("Waiting") && x.bCollideActors && (guest.Location - x.Location).Size2D() > x.CollisionRadius + World.CoopPartyMargin + 100f
                        && PutInside(r.World, lead, x)) { exit = x; break; }
                Assert.NotNull(exit);
                exitName = exit.ObjectName.ToString();
                _o.WriteLine($"player 1 in {exitName} (→ {((TriggerChangeLevel)exit).NewMapName}) at {lead.Location}");
                Assert.True((guest.Location - exit.Location).Size2D() > exit.CollisionRadius + World.CoopPartyMargin + 100f, $"partner {guest.Location} too close to the exit {exit.Location}");
            },
            [2420] = r =>
            {
                var exit = r.World.FindActor(exitName);
                var lead = r.Host.PawnOf(0);
                H23WillowTests.Teleport(guest, lead.Location.X, lead.Location.Y, lead.Location.Z, 0);
                r.World.PlaceBeside(guest, lead, 0, new List<Actor> { lead });
            },
        }, (r, f) =>
        {
            if (f > 2300 && f < 2420)
            {
                Assert.Null(Hp2LevelFlow.PendingTravel(r.World));
                if (r.World.WaitingForParty(r.Host.PawnOf(0))) heldTicks++;
            }
            if (travelTick == 0 && Hp2LevelFlow.PendingTravel(r.World) != null) travelTick = f;
        });
        _o.WriteLine($"exit held {heldTicks} ticks, travel {eh.Travel} at {travelTick}, partner from {guestStart}");
        Assert.True(heldTicks >= 60, $"held {heldTicks}");
        var nextMap = Hp2LevelFlow.MapOfUrl(eh.Travel);
        Assert.False(string.IsNullOrEmpty(nextMap));
        Assert.InRange(travelTick, 2420, 2430);

        var next = Hp2LevelFlow.CaptureTravel((PlayerPawn)eh.Host.PawnOf(0), H22FlowTests.Registry(game));
        int cutTicks = 0;
        var g = H24TransitionTests.Leg(nextMap, next, travelTick, travelTick + 1200, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [travelTick + 1] = r => Assert.True(r.Host.AddPlayer(1)),
        }, (r, f) =>
        {
            if (!InCut(r)) return;
            cutTicks++;
            Assert.True(r.Host.PawnOf(1).bHidden, $"{f}: partner visible in the arrival scene");
        });
        var gl = g.Host.PawnOf(0);
        var gg = g.Host.PawnOf(1);
        _o.WriteLine($"{nextMap} arrival scene {cutTicks} ticks; player 1 {gl.GetStateName()} at {gl.Location}, partner {gg.GetStateName()} at {gg.Location}");
        Assert.False(InCut(g));
        Assert.Equal("PlayerWalking", gg.GetStateName().ToString());
        Assert.False(gg.bHidden);
        Assert.True((gg.Location - gl.Location).Size2D() < 200f);
    }

    /// <summary>
    /// A bump-start scene with three players (Entryhall_hub, GSTATE020): partner 2 stands in it first, player 1 steps in
    /// (held: partner 3 is away), partner 3 walks up — the held touch is delivered as player 1's (HP2 scenes start only
    /// from player 1's touch; delivering the first partner's touch dropped the scene while the party stood in it).
    /// </summary>
    [SkippableFact]
    public void HeldBumpSceneStartsWhenTheThirdPlayerArrives()
    {
        CutScene scene = null;
        int setupAt = 0, playedAt = 0;
        H24TransitionTests.Leg("Entryhall_hub", Travel("GSTATE020", "Transition"), 0, 1800, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [1] = r => { Assert.True(r.Host.AddPlayer(1)); Assert.True(r.Host.AddPlayer(2)); },
        }, (r, f) =>
        {
            var lead = r.Host.PawnOf(0);
            PlayerPawn a = r.Host.PawnOf(1), b = r.Host.PawnOf(2);
            if (setupAt == 0 && f > 200 && !InCut(r) && lead.GetStateName().ToString() == "PlayerWalking")
            {
                foreach (var c in r.World.AllActors<CutScene>())
                {
                    if (!c.bBumpStarts || !c.bInCurrentGameState || !c.IsInState("Idle") || !c.bCollideActors) continue;
                    if ((b.Location - c.Location).Size2D() < c.CollisionRadius + World.CoopPartyMargin + 200f) continue;
                    if (!PutInside(r.World, a, c)) continue;
                    Assert.True(PutInside(r.World, lead, c));
                    scene = c;
                    break;
                }
                Assert.NotNull(scene);
                setupAt = f;
                Assert.Contains(scene, r.World.Level.CoopHeldGates);
                // the partner first in the volume's touch list (as when he stepped in before player 1)
                int ia = Array.IndexOf(scene.Touching, a), il = Array.IndexOf(scene.Touching, lead);
                Assert.True(ia >= 0 && il >= 0);
                if (il < ia) { scene.Touching[il] = a; scene.Touching[ia] = lead; }
                Assert.Equal(a, scene.Touching.First(x => x != null));
                _o.WriteLine($"{f}: {scene.ObjectName} held with player 1 and partner 2 in it, partner 3 at {(b.Location - scene.Location).Size2D():0} uu");
            }
            else if (setupAt > 0 && f == setupAt + 60)
            {
                Assert.False(scene.bPlaying, "the scene started without partner 3");
                Hp2CoopTestPlace(r.World, b, lead);
            }
            else if (setupAt > 0 && playedAt == 0 && scene.bPlaying) playedAt = f;
        });
        _o.WriteLine($"scene {scene?.ObjectName} set up at {setupAt}, played at {playedAt}");
        Assert.True(setupAt > 0);
        Assert.InRange(playedAt, setupAt + 61, setupAt + 63);
    }

    /// <summary>Adv7's back-to-Harry scene (CutScene10) with a partner on player 1's spot: both Harrys turn back.</summary>
    [SkippableFact]
    public void Adv7BackToHarryWithThePartyPresent()
    {
        bool done = false;
        var r = H24TransitionTests.Leg("Adv7SlythComRoom", Travel("GSTATE120", "Entryhall_hub"), 40, 1400, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [41] = run => Assert.True(run.Host.AddPlayer(1)),
            [400] = run =>
            {
                var lead = run.Host.PawnOf(0);
                var guest = run.Host.PawnOf(1);
                var back = (CutScene)run.World.FindActor("CutScene10");
                H23WillowTests.Teleport(lead, -1327f, -10060f, -291f, 16384);
                run.World.FarMoveActor(guest, lead.Location, false, true);
                _o.WriteLine($"CutScene10 at {back.Location} r{back.CollisionRadius} h{back.CollisionHeight} {back.CollideType} bump={back.bBumpStarts} state={back.bInCurrentGameState}; lead {lead.Location} {lead.GetStateName()} active={World.IsActivePartyMember(lead)}; guest active={World.IsActivePartyMember(guest)} hidden={guest.bHidden} cut={guest.bCoopCutHidden}");
                back.Trigger(lead, lead);
                back.Touch(lead);
                _o.WriteLine($"after touch: playing={back.bPlaying} held [{string.Join(",", run.World.Level.CoopHeldGates.Where(g => g != null).Select(g => g.ObjectName))}] present={run.World.PartyPresent(back)}");
            },
        }, (run, f) =>
        {
            if (f > 400 && !done && !((harry)run.Host.PawnOf(0)).bIsGoyle && !((harry)run.Host.PawnOf(1)).bIsGoyle) { done = true; _o.WriteLine($"both themselves at {f}"); }
        });
        Assert.True(done, "both Harrys turn back");
    }

    static void Hp2CoopTestPlace(World w, PlayerPawn p, PlayerPawn lead) => w.PlaceBeside(p, lead, 1, new List<Actor> { lead });

    /// <summary>Moves <paramref name="p"/> to a spot inside <paramref name="volume"/> that fits the world (FarMoveActor).</summary>
    internal static bool PutInside(World w, Actor p, Actor volume, List<string> log = null)
    {
        var c = volume.Location;
        for (float dz = 0f; dz <= 60f; dz += 20f)
            for (int ring = 0; ring <= 6; ring++)
                for (int k = 0; k < (ring == 0 ? 1 : 16); k++)
                {
                    var off = new Rotator(0, k * 4096, 0).Vector() * (ring * 20f);
                    var spot = new Vector(c.X + off.X, c.Y + off.Y, c.Z + dz);
                    bool moved = w.FarMoveActor(p, spot);
                    log?.Add($"{spot}->{(moved ? p.Location.ToString() : "x")}");
                    if (!moved || !p.IsOverlappingKw(volume, 0f)) continue;
                    if (!System.Linq.Enumerable.Contains(volume.Touching, p)) volume.BeginTouch(p);
                    return true;
                }
        return false;
    }

    /// <summary>
    /// Duel01 with a partner (owner HD1): the partner spectates from the duel's start (hidden, touches nothing, no input)
    /// to its end; after player 1 loses (forced, as Duel01MatchesGolden) the partner is no longer a spectator.
    /// </summary>
    [SkippableFact]
    public void DuelIsPlayerOnesAndThePartnerSpectates()
    {
        int duelTicks = 0, lostAt = 0;
        bool sawEnd = false;
        var r = H24TransitionTests.Leg("Duel01", null, 0, 1500, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [1] = run => Assert.True(run.Host.AddPlayer(1)),
        }, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            var p = run.Host.PawnOf(1);
            if (h.bInDuelingMode)
            {
                duelTicks++;
                Assert.True(p.bSoloSpectator && p.bHidden && !p.bCollideActors, $"{f}: partner not spectating the duel");
                Assert.Equal("Duel", run.World.SoloSection.Text);
                if (f == 700)
                {
                    h.AddHealth(-h.GetHealthCount());
                    h.CheckIfHarryLostDuel();
                    lostAt = f;
                }
            }
            else if (duelTicks > 0)
            {
                Assert.False(p.bSoloSpectator, $"{f}: partner still spectating after the duel");
                sawEnd = true;
            }
        });
        _o.WriteLine($"duel {duelTicks} ticks, lost at {lostAt}, travel {r.Travel} at {r.Ticks}");
        Assert.True(duelTicks > 100);
        Assert.Equal(700, lostAt);
        Assert.True(sawEnd);
        Assert.False(r.World.InSoloSection);
    }

    /// <summary>
    /// Entryhall_hub after Snape's lesson (GSTATE050) with a partner: a partner's bump at a cauldron does nothing
    /// (owner HD2: mixing is player 1's); player 1's bump mixes the party's ingredients; a hurt partner drinks one of
    /// the party's potions (player 1's counter goes down, the partner's health up).
    /// </summary>
    [SkippableFact]
    public void PotionMixingIsPlayerOnesAndPotionsAreShared()
    {
        var r = H24TransitionTests.Leg("Entryhall_hub", Travel("GSTATE050", "Grandstaircase_hub"), 40, 60, null,
            new Dictionary<int, Action<H22FlowTests.Run>> { [41] = run => Assert.True(run.Host.AddPlayer(1)) });
        var lead = (harry)r.Host.PawnOf(0);
        var guest = (harry)r.Host.PawnOf(1);
        var cauldron = (CauldronMixing)r.World.FindActor("CauldronMixing1");   // no Event (CauldronMixing0 starts Snape's scene)
        cauldron.StartMixOn = CauldronMixing.EStartMixOn.StartMixOn_Bump;
        cauldron.bMixingEnabled = true;
        lead.managerStatus.IncrementCount(typeof(StatusGroupPotionIngr), typeof(StatusItemWiggenBark), 2);
        lead.managerStatus.IncrementCount(typeof(StatusGroupPotionIngr), typeof(StatusItemFlobberMucus), 2);
        Assert.Same(lead.managerStatus, guest.CoopPartyStatus);
        Assert.Same(lead.managerStatus, lead.CoopPartyStatus);

        cauldron.Bump(guest);
        Assert.False(cauldron.IsInState("Mixing"), "a partner's bump started the mixing");
        cauldron.Bump(lead);
        Assert.True(cauldron.IsInState("Mixing"));
        for (int i = 0; i < 900 && cauldron.IsInState("Mixing"); i++) r.Host.Step(r.Host.Tick, null);
        _o.WriteLine($"mixing done: cauldron {cauldron.GetStateName()}, potions {lead.PotionsCount()}, harry {lead.GetStateName()}");
        Assert.Equal(2, lead.PotionsCount());

        int full = guest.managerStatus.GetHealthPotentialCount();
        guest.managerStatus.SetHealthCount(full / 2);
        guest.DoDrinkWiggenwell();
        for (int i = 0; i < 300; i++) r.Host.Step(r.Host.Tick, null);
        _o.WriteLine($"partner drank: party potions {lead.PotionsCount()}, partner health {guest.GetHealthCount()}/{full}");
        Assert.Equal(1, lead.PotionsCount());
        Assert.True(guest.GetHealthCount() > full / 2);
    }

    /// <summary>
    /// A partner who dies (Ch1Rictusempra after the arrival scene, 2 players) faints and asks for "LoadGame 0" as player 1
    /// would: the level is reloaded for the party (the presentation loads the checkpoint for everyone).
    /// </summary>
    [SkippableFact]
    public void PartnerDeathReloadsTheLevelForTheParty()
    {
        var travel = Travel("GSTATE030", "Grandstaircase_hub");
        int diedAt = 0, reloadAt = 0;
        H22FlowTests.Play("Ch1Rictusempra", travel, 3200, players: 2, each: (r, t) =>
        {
            var p = (harry)r.Host.PawnOf(1);
            if (t == 2500)
            {
                Assert.Equal("PlayerWalking", p.GetStateName().ToString());
                p.TakeDamage(1000, p, p.Location, Vector.Zero, new Name("Hurt"));
                diedAt = t;
            }
            if (reloadAt == 0 && Hp2LevelFlow.IsReload(r.World)) reloadAt = t;
        });
        _o.WriteLine($"partner died at {diedAt}, reload requested at {reloadAt}");
        Assert.True(reloadAt > diedAt && reloadAt < diedAt + 400, $"reload at {reloadAt}");
    }
}
