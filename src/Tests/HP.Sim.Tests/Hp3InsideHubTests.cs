using System;
using System.Linq;
using HP.Game.HP3;
using Unreal.Formats.Tests;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.12: HP3_InsideHub in GState010 â€” the castle hub the Carpe Retractum challenge returns to
/// (0700Ch1Chal_InsHubDoor_010: SetGameState GState010, ChangeLevel HP3_InsideHub).
/// </summary>
public class Hp3InsideHubTests
{
    readonly ITestOutputHelper _o;
    public Hp3InsideHubTests(ITestOutputHelper o) { _o = o; }

    /// <summary>The hub as the travel from the challenge loads it: the game state carried in the URL (?GameState=).</summary>
    internal static World Load(string gameState, out SimHost host, int players = 1)
    {
        HP.Game.HP3.Unported.Reset();
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), "HP3_InsideHub");
        w.Ue2GameStateOption = gameState;
        w.BeginPlay();
        host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        for (int s = 0; s < players; s++) Assert.True(host.AddPlayer(s), $"slot {s} could not join");
        return w;
    }

    internal sealed class Run
    {
        public World w; public SimHost host; public KWHeroController controller; public ITestOutputHelper o;
        public int Players = 1;
        public readonly System.Collections.Generic.List<string> Scenes = new System.Collections.Generic.List<string>();
        public Pawn Hero => controller.Pawn;
        public string Where => $"{Hero?.ObjectName} {Hero?.Location} {Hero?.Physics} scene {KWCutScene.Playing(w)?.ScriptFileName}";
        public bool Playing(string scene) => string.Equals(KWCutScene.Playing(w)?.ScriptFileName, scene, StringComparison.OrdinalIgnoreCase);
        public bool Played(string scene) => Scenes.Contains(scene.ToUpperInvariant());
        /// <summary>Called after every step (test tracing).</summary>
        public Action AfterStep;
        /// <summary>H3.29: the test player's own rhythms belong to the run, not to the process (they were statics, carried
        /// from whatever test had run before on the process or the thread, and shared by tests running in parallel):
        /// the minigames' sway (Hp3MiniGameTests.Footwork), the exam's dodge (Hp3HarryExamTests.DodgeStrafe), the
        /// skeleton fights' strafe (Hp3ShackTests.Strafe; SmartStrafe while set).</summary>
        public int SwayDir = 1, SwayClock, SwayPeriod = int.Parse(Environment.GetEnvironmentVariable("DEV_SWAY") ?? "45");
        public int DodgeDir = 1, DodgeClock;
        public bool SmartStrafe;
        public float StrafeDir = 1f;
        public int StrafeStuck, StrafeSince;
        public void Step(DeviceInput[] input)
        {
            host.Step(host.Tick, input);
            var p = KWCutScene.Playing(w)?.ScriptFileName;
            if (p != null && (Scenes.Count == 0 || Scenes[^1] != p.ToUpperInvariant())) { Scenes.Add(p.ToUpperInvariant()); o.WriteLine($"t{w.Level.TimeSeconds:0.0} scene {p}"); }
            AfterStep?.Invoke();
        }
        public void Idle(int ticks, Func<bool> until = null)
        {
            for (int i = 0; i < ticks && (until == null || !until()); i++) Step(null);
        }
        public void WaitScenes(float maxSeconds = 90f)
        {
            Idle(10);
            for (int i = 0; i < 60 * maxSeconds && (KWCutScene.Playing(w) != null || controller.Pawn == null); i++) Step(null);
        }
        /// <summary>Walks the waypoints by input until <paramref name="until"/> holds (a scene started by touch).</summary>
        public void WalkUntil(int ticks, string goal, Func<bool> until, params Hp3Autopilot.Waypoint[] waypoints)
        {
            var routes = Enumerable.Range(0, Players).Select(_ => new Hp3Autopilot(w, waypoints)).ToArray();
            var input = new DeviceInput[Players];
            for (int i = 0; i < ticks && !until(); i++)
            {
                for (int slot = 0; slot < Players; slot++)
                {
                    input[slot] = default;
                    var seat = slot == 0 ? Hp3Game.GetHeroController(w) : host.ControllerOf(slot) as KWHeroController;
                    routes[slot].Think(seat, ref input[slot]);
                }
                Step(input);
            }
            for (int slot = 0; slot < Players; slot++)
                o.WriteLine($"slot {slot}: {host.PlayerPawnOf(slot)?.Location}\n{string.Join("\n", routes[slot].Log)}");
            Assert.True(until(), $"Harry should {goal}: {Where}");
        }
    }

    /// <summary>hp3content3: the hero follows <paramref name="leader"/> by input as a player would â€” walking the
    /// leader's trail (a point every 64 UU, dropped up to the nearest one after a scene moves the hero), keeping
    /// â‰120 UU behind â€” until <paramref name="until"/> holds.</summary>
    internal static void FollowTrail(Run r, Pawn leader, int ticks, string goal, Func<bool> until)
    {
        var seats = Enumerable.Range(0, r.Players).Select(i => Assert.IsAssignableFrom<KWHeroController>(r.host.ControllerOf(i))).ToArray();
        var followers = seats.Select(controller => new TrailFollower(r.w, controller, leader.Location)).ToArray();
        var input = new DeviceInput[r.Players];
        for (int t = 0; t < ticks && !until(); t++)
        {
            bool inScene = KWCutScene.Playing(r.w) != null;
            for (int i = 0; i < followers.Length; i++) input[i] = followers[i].Think(leader.Location, inScene);
            r.Step(input);
        }
        Assert.True(until(), $"Harry should {goal}: {r.Where}; {leader.ObjectName} at {leader.Location} {leader.Controller?.GetStateName()}");
    }

    sealed class TrailFollower
    {
        readonly System.Collections.Generic.Queue<Vector> crumbs = new();
        readonly Hp3Autopilot.Waypoint waypoint;
        readonly Hp3Autopilot pilot;
        readonly KWHeroController controller;
        Vector last;
        bool wasInScene;

        public TrailFollower(World world, KWHeroController controller, Vector start)
        {
            this.controller = controller;
            last = start;
            waypoint = new Hp3Autopilot.Waypoint { At = start, Radius = 40f, Until = () => false, Name = "trail" };
            pilot = new Hp3Autopilot(world, new[] { waypoint }) { StuckTicks = int.MaxValue };
        }

        public DeviceInput Think(Vector leader, bool inScene)
        {
            var hero = controller.Pawn;
            if (hero == null || inScene) { wasInScene = true; return default; }
            if (wasInScene && crumbs.Count > 0)
            {
                var arr = crumbs.ToArray();
                int best = 0;
                for (int k = 1; k < arr.Length; k++) if ((arr[k] - hero.Location).Size() < (arr[best] - hero.Location).Size()) best = k;
                for (int k = 0; k <= best; k++) crumbs.Dequeue();
            }
            wasInScene = false;
            if ((leader - last).Size() > 64f) { crumbs.Enqueue(leader); last = leader; }
            while (crumbs.Count > 0 && (crumbs.Peek() - hero.Location).Size2D() < 48f) crumbs.Dequeue();
            var input = new DeviceInput();
            if (crumbs.Count > 0 && (leader - hero.Location).Size2D() > 120f)
            {
                waypoint.At = crumbs.Peek();
                pilot.Think(controller, ref input);
            }
            return input;
        }
    }

    /// <summary>hp3content4: the hero walks by input toward <paramref name="goal"/> along the map's navigation network â€”
    /// each half second the next point of the cheapest path (Hp3Game.FindPathToward, the UE2 path search the guides use)
    /// becomes the autopilot's waypoint, the goal itself once the path is done â€” until <paramref name="until"/>.</summary>
    internal static void NavWalk(Run r, Actor goal, int ticks, string what, Func<bool> until)
    {
        Hp3Autopilot pilot = null;
        var log = new System.Collections.Generic.List<string>();
        var inputs = new DeviceInput[r.controller.PlayerIndex + 1];
        int plans = 0;
        for (int t = 0; t < ticks && !until(); t++)
        {
            if ((pilot == null || pilot.Done || pilot.Stuck) && r.controller.Pawn != null && KWCutScene.Playing(r.w) == null && plans < 20)
            {
                plans++;
                var path = Hp3Game.PathToward(r.controller, goal) ?? new System.Collections.Generic.List<NavigationPoint>();
                var wps = path.Select(n => new Hp3Autopilot.Waypoint { At = n.Location, Radius = 24f, Name = n.ObjectName.ToString() }).ToList();
                wps.Add(new Hp3Autopilot.Waypoint { At = goal.Location, Radius = 16f, Name = goal.ObjectName.ToString() });
                log.Add($"t{r.w.Level.TimeSeconds:0.0} plan from {r.Hero?.Location}: {string.Join(" ", wps.Select(x => x.ToString()))}");
                pilot = new Hp3Autopilot(r.w, wps) { StuckTicks = 300 };
            }
            if (pilot == null) { r.Step(null); continue; }
            inputs[r.controller.PlayerIndex] = default;
            pilot.Think(r.controller, ref inputs[r.controller.PlayerIndex]);
            r.Step(inputs);
            if (pilot.Done || pilot.Stuck) { log.AddRange(pilot.Log); }
        }
        if (pilot != null && !pilot.Done) log.AddRange(pilot.Log);
        foreach (var l in log) r.o.WriteLine(l);
        Assert.True(until(), $"Harry should {what}: {r.Where}");
    }

    /// <param name="from">H3.26: the level the hero travelled from (KWPawn.PreviousLevelName → KWHeroController.TravelPostAccept:
    /// the SmartStart for it, as the session's travel does before the first tick); null: a direct load.</param>
    internal static Run StartMap(ITestOutputHelper o, string map, string gameState, int players = 1, string from = null)
    {
        HP.Game.HP3.Unported.Reset();
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map);
        w.Ue2GameStateOption = gameState;
        w.BeginPlay();
        var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        for (int slot = 0; slot < players; slot++) Assert.True(host.AddPlayer(slot), $"slot {slot} could not join");
        var r = new Run { w = w, host = host, controller = Hp3Game.GetHeroController(w), o = o, Players = players };
        if (from != null && r.controller.Pawn is KWPawn traveller) { traveller.PreviousLevelName = from; r.controller.TravelPostAccept(); }
        // The level-start scene can hand over to the next one after a gap: wait for a whole second without a scene.
        for (int quiet = 0, i = 0; quiet < 60 && i < 60 * 120; i++)
        {
            r.Step(null);
            quiet = KWCutScene.Playing(w) == null && r.controller.Pawn != null ? quiet + 1 : 0;
        }
        return r;
    }

    /// <summary>
    /// hp3content3: HP3_GroundsHub at GState040, as the Inside Hub's grounds door loads it (LevelLoadGrounds010:
    /// SetGameState GState040, ChangeLevel HP3_GroundsHub) â€” LevelStart_GroundsHub_GState040 and 4000GroundsIntro
    /// (Neville LeadActor Harry NevRoute01), Harry follows Neville down through the grounds by input (the pixie-game
    /// teaser 4025PixieGameTeaser on the way) to the Care of Magical Creatures gate: ChangeLevelCOMC â†’ HP3_COMC.
    /// </summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(3)]
    public void Grounds040_FollowNevilleToComcByInput(int players)
    {
        var r = StartMap(_o, "HP3_GroundsHub", "GSTATE040", players);
        Assert.True(r.Played("4000GroundsIntro"), "the grounds open with 4000GroundsIntro");
        var party = Enumerable.Range(0, players).Select(i => Assert.IsAssignableFrom<Pawn>(r.host.PlayerPawnOf(i))).ToArray();
        var starts = party.Select(pawn => pawn.Location).ToArray();
        var neville = Assert.IsAssignableFrom<Pawn>(r.w.FindActor("Neville3"));
        Assert.Equal("stateLeadingActor", neville.Controller?.GetStateName().ToString());
        FollowTrail(r, neville, 60 * 150, "follow Neville to the COMC gate", () => Hp3Game.PendingTravel(r.w) != null);
        r.o.WriteLine($"gate: {r.Where}; scenes {string.Join(", ", r.Scenes)}; travel {Hp3Game.PendingTravel(r.w)}");
        Assert.True(r.Played("4025PixieGameTeaser"), "the pixie-game teaser on the way");
        Assert.True(r.Played("ChangeLevelCOMC"));
        Assert.StartsWith("HP3_COMC", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
        for (int i = 0; i < players; i++)
        {
            Assert.Same(party[i], r.host.PlayerPawnOf(i));
            Assert.True((party[i].Location - starts[i]).Size2D() > 500f, $"slot {i} should cross the grounds");
            Assert.True((party[i].Location - r.Hero.Location).Size() < 240f, $"slot {i} should reach the gate with Harry");
        }
    }

    internal static Run Start010(ITestOutputHelper o, int players = 1)
    {
        var w = Load("GSTATE010", out var host, players);
        var r = new Run { w = w, host = host, controller = Hp3Game.GetHeroController(w), o = o, Players = players };
        r.WaitScenes();
        Assert.True(r.Played("1005TASKEDSHOP"), "the hub opens with 1005TaskedShop");
        return r;
    }

    /// <summary>
    /// hp3content3: GState010 from the opening scene to Fred and George's shop by input. 1005TaskedShop ends with
    /// Fred leading Harry (OnExit LeadActor Harry FredRoute1: KWAIController.LeadActor, stateLeadingActor with the UE2
    /// path search over the map's navigation network); Harry follows him across the entrance hall and up to the grand
    /// staircase, steps onto the first-floor moving stair (CutSceneTrigger36 â†’ movingStairs01To03: the stair swings to
    /// the third floor), walks the fixed flight to the fifth floor where 1030MeetMcGandDumbl plays (Fred then leads along
    /// FredRoute2), takes the moving stair 5 â†’ 7 (movingStairs05To07) and walks to the shop: 1035HermioneExit (Hermione
    /// leaves, the scene continues into the shop's introduction and sets the next objective).
    /// </summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(3)]
    public void Hub010_ToTheShopByInput(int players)
    {
        var r = Start010(_o, players);
        RouteToTheShop(r);
    }

    internal static void RouteToTheShop(Run r)
    {
        var fred = Assert.IsAssignableFrom<Pawn>(r.w.FindActor("Fred0"));
        Assert.Equal("stateLeadingActor", (fred.Controller as KWAIController)?.GetStateName().ToString());
        r.o.WriteLine($"after 1005: {r.Where}; Fred leads, state {fred.Controller?.GetStateName()}");
        // Across the entrance hall, up the steps, through the west door, along the corridor to the grand staircase.
        r.WalkUntil(60 * 90, "step onto the first-floor moving stair", () => r.Playing("movingStairs01To03"),
            Hp3Autopilot.P(165f, 15f, 30f), Hp3Autopilot.P(190f, 410f, 30f), Hp3Autopilot.P(160f, 860f, 30f),
            Hp3Autopilot.P(106f, 957f, 30f), Hp3Autopilot.P(-327f, 944f, 30f), Hp3Autopilot.P(-420f, 853f, 30f),
            Hp3Autopilot.P(-720f, 862f, 30f), Hp3Autopilot.P(-809f, 1006f, 30f), Hp3Autopilot.P(-1107f, 1000f, 30f),
            Hp3Autopilot.P(-1340f, 1001f, 30f), Hp3Autopilot.P(-1607f, 997f, 30f), Hp3Autopilot.P(-1623f, 614f, 30f),
            Hp3Autopilot.P(-1635f, 220f, 30f), Hp3Autopilot.P(-1852f, 282f, 30f), Hp3Autopilot.P(-2207f, 258f, 30f),
            Hp3Autopilot.P(-2207f, -15f, 30f), Hp3Autopilot.P(-2069f, -48f, 10f));
        r.WaitScenes();
        r.o.WriteLine($"third floor: {r.Where}");
        for (int slot = 0; slot < r.Players; slot++)
            Assert.True(r.host.PlayerPawnOf(slot)?.Location.Z > 950f, $"the moving stair should take slot {slot} to the third floor");
        // The fixed flight to the fifth floor; 1030MeetMcGandDumbl at its top.
        r.WalkUntil(60 * 60, "meet McGonagall and Dumbledore", () => r.Playing("1030MeetMcGandDumbl"),
            Hp3Autopilot.P(-610f, 284f, 30f), Hp3Autopilot.P(-922f, 256f, 30f), Hp3Autopilot.P(-1259f, 293f, 30f),
            Hp3Autopilot.P(-1564f, 270f, 30f), Hp3Autopilot.P(-2014f, 273f, 30f), Hp3Autopilot.P(-2207f, 275f, 30f),
            Hp3Autopilot.P(-2272f, -43f, 20f));
        r.WaitScenes();
        Assert.Equal("stateLeadingActor", (fred.Controller as KWAIController)?.GetStateName().ToString());
        r.o.WriteLine($"fifth floor: {r.Where}");
        // The moving stair 5 â†’ 7.
        r.WalkUntil(60 * 40, "step onto the fifth-floor moving stair", () => r.Playing("movingStairs05To07"),
            Hp3Autopilot.P(-2228f, -300f, 30f), Hp3Autopilot.P(-2069f, -139f, 10f));
        r.WaitScenes();
        r.o.WriteLine($"seventh floor: {r.Where}");
        for (int slot = 0; slot < r.Players; slot++)
            Assert.True(r.host.PlayerPawnOf(slot)?.Location.Z > 1990f, $"the moving stair should take slot {slot} to the seventh floor");
        // Along the seventh floor to the shop.
        r.WalkUntil(60 * 60, "reach the shop", () => r.Playing("1035HermioneExit"),
            Hp3Autopilot.P(-454f, -116f, 30f), Hp3Autopilot.P(131f, -354f, 30f), Hp3Autopilot.P(118f, -1053f, 30f),
            Hp3Autopilot.P(481f, -1174f, 20f));
        r.WaitScenes();
        r.o.WriteLine($"after the shop scene: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        Assert.False(r.Played("movingStairs03To01"), "no stair taken back down");
        Assert.False(r.Played("movingStairs07To05"), "no stair taken back down");
    }

    /// <summary>
    /// hp3content3: from the shop (after <see cref="RouteToTheShop"/>) out past 1051ShopExit to the corridor:
    /// 1060PeevesIntro1 ("Defeat Peeves"; the portcullises drop), then the fight by input â€” Harry locks on Peeves (his
    /// embedded CompanionSpellTrigger), casts Rictusempra with Ron's cast (the companions cast at the hero's target), each
    /// combined hit stuns him and costs a wave; after three, stateDefeated sends PortShort â†’ 1080PortShort.
    /// </summary>
    internal static void RouteToPeevesAndDefeatHim(Run r)
    {
        r.WalkUntil(60 * 40, "leave the shop into the Peeves corridor", () => r.Playing("1060PeevesIntro1"),
            Hp3Autopilot.P(479f, -2405f, 30f), Hp3Autopilot.P(483f, -2236f, 30f), Hp3Autopilot.P(479f, -1700f, 30f),
            Hp3Autopilot.P(478f, -1154f, 20f));
        r.WaitScenes();
        var peeves = Assert.IsType<Peeves>(r.w.FindActor("peeves1"));
        r.o.WriteLine($"after 1060: {r.Where}; Peeves {peeves.Location} {peeves.GetStateName()} active {peeves.bActive}");
        Assert.True(peeves.bActive, "1060PeevesIntro1 sets Peeves going");
        var trig = Assert.IsType<CompanionSpellTrigger>(peeves.aCompanionSpellTrigger);
        for (int round = 0; round < 40 && !peeves.bHasBeenDefeated; round++)
        {
            r.Idle(60 * 8, () => trig.bProjTarget && peeves.GetStateName().ToString() != "stateLoseArmor" && KWCutScene.Playing(r.w) == null);
            var locked = Hp3Ch1Tests.AimAndLock(r.host, r.controller, trig);
            // Hold the cast on him while Ron readies his (the companion checks the lock every 0.25 s, then waits 0.7-0.8 s /
            // CompanionsCastOnMeSpeedMag before aiming: stateCOCSTStart), then release; Ron casts after the lead char.
            HoldAim(r, trig, 100);
            int wave = peeves.CurrentWave;
            r.Idle(60 * 3, () => peeves.CurrentWave != wave);
            r.o.WriteLine($"round {round}: locked {locked?.ObjectName}, wave {wave} -> {peeves.CurrentWave}, Peeves {peeves.GetStateName()} at {peeves.Location}; {r.Where} health {r.Hero?.Health}; trig main {trig.MainPlayerActivateTime:0.0} comp {trig.CompanionActivateTime[0]:0.0}/{trig.CompanionActivateTime[1]:0.0}");
        }
        Assert.True(peeves.bHasBeenDefeated, "Peeves defeated by the heroes' casts");
        r.Idle(60 * 5, () => r.Played("1080PortShort"));
    }

    /// <summary>Keeps the hero's cast held (Fire) and the camera on <paramref name="target"/> for <paramref name="ticks"/>.</summary>
    internal static void HoldAim(Run r, Actor target, int ticks)
    {
        var c = r.controller;
        for (int i = 0; i < ticks; i++)
        {
            var cam = c.rCameraRot();
            var aim = (target.Location - c.vCameraStart()).Rotation();
            var input = new DeviceInput
            {
                aTurn = Math.Clamp((short)(aim.Yaw - cam.Yaw) / 3000f, -1f, 1f),
                aLookUp = Math.Clamp((short)(aim.Pitch - cam.Pitch) / 3000f, -1f, 1f),
                Buttons = DeviceButtons.Fire,
            };
            r.Step(new[] { input });
        }
    }

    /// <summary>After 1080PortShort (the portrait shortcut down to the entrance hall; OnExit Neville LeadActor Harry
    /// NevRoute1): Harry follows Neville to the grounds door, CutSceneTrigger32 â†’ LevelLoadGrounds010 (SetGameState
    /// GState040, ChangeLevel HP3_GroundsHub).</summary>
    internal static void FollowNevilleToTheGrounds(Run r)
    {
        r.WaitScenes();
        var neville = Assert.IsAssignableFrom<Pawn>(r.w.FindActor("Neville0"));
        r.o.WriteLine($"after 1080: {r.Where}; Neville {neville.Location} {neville.Controller?.GetStateName()}");
        Assert.Equal("stateLeadingActor", neville.Controller?.GetStateName().ToString());
        r.WalkUntil(60 * 60, "follow Neville to the grounds door", () => r.Playing("LevelLoadGrounds010") || Hp3Game.PendingTravel(r.w) != null,
            Hp3Autopilot.P(247f, 705f, 30f), Hp3Autopilot.P(464f, 817f, 30f), Hp3Autopilot.P(1047f, 1013f, 30f), Hp3Autopilot.P(1071f, 1025f, 15f));
        r.Idle(60 * 3, () => Hp3Game.PendingTravel(r.w) != null);
        r.o.WriteLine($"grounds door: {r.Where}; state {r.w.Level.CurrentGameState}; travel {Hp3Game.PendingTravel(r.w)}");
    }

    /// <summary>
    /// hp3content3: the Inside Hub's first visit (GState010) start to finish by input â€” the shop route
    /// (<see cref="Hub010_ToTheShopByInput"/>), Peeves (1051ShopExit, 1060PeevesIntro1, the fight: three combined casts with
    /// Ron, stateDefeated â†’ PortShort), 1080PortShort, Neville's lead to the grounds door and LevelLoadGrounds010
    /// (GState040, HP3_GroundsHub). â‰100 s.
    /// </summary>
    [SkippableFact]
    public void Hub010_PlaysToTheGroundsByInput()
    {
        var r = Start010(_o);
        RouteToTheShop(r);
        RouteToPeevesAndDefeatHim(r);
        Assert.True(r.Played("1080PortShort"), "Peeves' defeat sends PortShort");
        FollowNevilleToTheGrounds(r);
        Assert.True(r.Played("LevelLoadGrounds010"), "the grounds door's scene");
        Assert.Equal("GState040", r.w.Level.CurrentGameState, ignoreCase: true);
        Assert.StartsWith("HP3_GroundsHub", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// hp3content4: the Inside Hub's GState060 visit (after Care of Magical Creatures: 4076COMCExit sets GState060 and
    /// changes level here) by input â€” 6130TaskedTrans, Harry walks (the navigation network's path) to the first-floor
    /// corridor where 6150PeevesIntro2 plays.
    /// </summary>
    [SkippableFact]
    public void Hub060_PlaysToTheTransfigurationChallengeByInput()
    {
        var r = StartMap(_o, "HP3_InsideHub", "GSTATE060");
        Assert.True(r.Played("6130TaskedTrans"), "the hub opens with 6130TaskedTrans");
        var trig = r.w.Actors.OfType<CutSceneTrigger>().First(t => t.Event == "6150PeevesIntro2");
        NavWalk(r, trig, 60 * 120, "reach Peeves' second corridor", () => r.Playing("6150PeevesIntro2"));
        r.WaitScenes();
        r.o.WriteLine($"after 6150: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        var peeves = Assert.IsType<Peeves>(r.w.FindActor("peeves2"));
        r.o.WriteLine($"Peeves2 {peeves.Location} {peeves.GetStateName()} active {peeves.bActive} type {peeves._PeevesType} spell trig {peeves.aSpellTrigger?.ObjectName} comp trig {peeves.aCompanionSpellTrigger?.ObjectName}");
        // A combined cast (Ron with Harry and Hermione at Peeves' embedded companion target) stuns him (stateVulnerable);
        // then Ron's own Carpe Retractum at his spell trigger pulls a wave of armour off; five waves.
        var comp = peeves.aCompanionSpellTrigger;
        var own = peeves.aSpellTrigger;
        for (int round = 0; round < 40 && !peeves.bHasBeenDefeated; round++)
        {
            r.Idle(60 * 8, () => KWCutScene.Playing(r.w) == null && (peeves.IsInState("stateVulnerable") && own.bProjTarget
                                 || comp.bProjTarget && peeves.GetStateName().ToString() != "stateLoseArmor"));
            bool stunned = peeves.IsInState("stateVulnerable");
            Actor target = stunned ? own : comp;
            var locked = Hp3Ch1Tests.AimAndLock(r.host, r.controller, target);
            HoldAim(r, target, stunned ? 40 : 100);
            int wave = peeves.CurrentWave;
            r.Idle(60 * 3, () => peeves.CurrentWave != wave || !stunned && peeves.IsInState("stateVulnerable"));
            r.o.WriteLine($"round {round}: {(stunned ? "retractum" : "combined")} locked {locked?.ObjectName}, wave {wave} -> {peeves.CurrentWave}, Peeves {peeves.GetStateName()}; {r.Where} health {r.Hero?.Health}");
        }
        Assert.True(peeves.bHasBeenDefeated, "Peeves defeated");
        r.Idle(60 * 10, () => r.Played("6170PeevesExit2"));
        r.WaitScenes();
        r.o.WriteLine($"after 6170: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        var cs = KWCutScene.Playing(r.w);
        if (cs != null)
            foreach (var cc in cs.CutControllers)
                if (cc != null) r.o.WriteLine($"  thread {cc.ObjectName} pawn {cc.Pawn?.ObjectName} state {cc.GetStateName()} action {cc.ActionNum}/{cc.Actions.Count} {(cc as KWCutControllerII)?.GetCurrentAction()?.GetType().Name} {(cc as KWCutControllerII)?.GetCurrentAction()?.GetActionString()}");
        Assert.Null(cs);
        Assert.Equal("harry", r.Hero?.Tag.ToString(), ignoreCase: true);
        // Into the transfiguration classroom: 6180TransIntro â†’ ChangeLevel HP3_Ch2Draconifors.
        var trans = r.w.Actors.OfType<CutSceneTrigger>().First(t => t.Event == "6180TransIntro");
        NavWalk(r, trans, 60 * 90, "reach the transfiguration classroom", () => r.Playing("6180TransIntro") || Hp3Game.PendingTravel(r.w) != null);
        r.Idle(60 * 180, () => Hp3Game.PendingTravel(r.w) != null);
        r.o.WriteLine($"classroom: {r.Where}; state {r.w.Level.CurrentGameState}; travel {Hp3Game.PendingTravel(r.w)}; scenes {string.Join(", ", r.Scenes)}");
        Assert.True(r.Played("6180TransIntro"));
        Assert.StartsWith("HP3_Ch2Draconifors", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Probe (HP_PROBE=1): the GState010 hub after its opening scenes â€” the cut scenes that played, the hero, and
    /// the in-state cut-scene triggers, level changes and spell triggers by distance. Output: work\logs\sim\hp3_insidehub_010.txt.</summary>
    [SkippableFact]
    public void Probe010()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Load("GSTATE010", out var host);
        var lines = new System.Collections.Generic.List<string> { $"state {w.Level.CurrentGameState}" };
        var started = new System.Collections.Generic.List<string>();
        for (int t = 0; t < 60 * 180; t++)
        {
            host.Step(host.Tick, null);
            var p = KWCutScene.Playing(w)?.ScriptFileName;
            if (p != null && !started.Contains(p)) { started.Add(p); lines.Add($"t{t / 60f:0.0} scene {p}"); }
            if (t > 120 && p == null && t % 60 == 0 && started.Count > 0 && KWCutScene.Playing(w) == null) break;
        }
        var hc = Hp3Game.GetHeroController(w);
        var hero = hc?.Pawn;
        lines.Add($"hero {hero?.GetType().Name} {hero?.ObjectName} at {hero?.Location} ctrl {hc?.GetStateName()} travel {Hp3Game.PendingTravel(w)}");
        foreach (var a in w.Actors.Where(a => a != null && a.bInCurrentGameState && (a is CutSceneTrigger || a is ChangeLevelTrigger || a is SpellTrigger || a.GetType().Name.Contains("Trigger") && a.Event.ToString().StartsWith("Cut", StringComparison.OrdinalIgnoreCase)))
                     .OrderBy(a => hero == null ? 0 : (a.Location - hero.Location).Size()))
        {
            string extra = a is ChangeLevelTrigger cl ? $" -> {cl.NewMapName}" : "";
            lines.Add($"{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} group {a.Group} at {a.Location} r {a.CollisionRadius} h {a.CollisionHeight} dist {(hero == null ? 0 : (a.Location - hero.Location).Size()):0}{extra}");
        }
        void Pawns(string when)
        {
            foreach (var p in w.Actors.OfType<KWPawn>().Where(p => p.bInCurrentGameState && !p.bHidden && hero != null && (p.Location - hero.Location).Size() < 1500f))
                lines.Add($"{when}: {p.GetType().Name} {p.ObjectName} tag {p.Tag} at {p.Location} state {p.GetStateName()} ctrl {p.Controller?.GetType().Name} {p.Controller?.GetStateName()}");
        }
        Pawns("after scenes");
        for (int t = 0; t < 60 * 15; t++) host.Step(host.Tick, null);
        Pawns("15 s later");
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, "hp3_insidehub_010.txt"), lines);
        _o.WriteLine(string.Join("\n", lines.Take(60)));
    }
}
