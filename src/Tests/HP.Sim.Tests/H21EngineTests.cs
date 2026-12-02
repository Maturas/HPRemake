using HP.Game.HP2;
using HP.Sim;
using HP.Sim.Collision;
using HP.Sim.Engine;
using HP.Sim.Levels;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.1: the KnowWonder v79 (HP2) engine layer in HP.Sim — GState screening at load (ULevel::ScreenActorsByGameState),
/// oval / oriented cylinder primitives, the new Actor/PlayerPawn functions, and that none of it changes HP1 (v76).
/// </summary>
public class H21EngineTests
{
    readonly ITestOutputHelper _o;
    public H21EngineTests(ITestOutputHelper o) { _o = o; }

    const string Master = "GSTATE000,GSTATE010,GSTATE020,GSTATE030";

    static World Empty(int version)
    {
        var w = new World { EngineVersion = version };
        w.CreateLevelInfo();
        return w;
    }

    static T Add<T>(World w, T a, string group = null, string excl = null) where T : Actor
    {
        a.ObjectName = typeof(T).Name + w.Actors.Count;
        if (group != null) a.Group = group;
        if (excl != null) a.ExcludeGameStates = excl;
        return w.AddLevelActor(a);
    }

    static PlayerPawn Player(World w, string state)
    {
        var p = Add(w, new PlayerPawn());
        p.bIsPlayer = true;
        p.GameStateMasterList = Master;
        p.CurrentGameState = state;
        return p;
    }

    [Fact]
    public void ScreeningFollowsGroupTokensAndExcludes()
    {
        var w = Empty(79);
        Player(w, "GState020");
        var inState = Add(w, new Actor(), "None,GState020,GrandStairCase,GState130");
        var otherState = Add(w, new Actor(), "None,GState010,HallWay1");
        var noToken = Add(w, new Actor(), "None,Infirmary");
        var excluded = Add(w, new Actor(), "None,GState020", "GState020,GState030");
        var excludedNoToken = Add(w, new Actor(), "None", "gstate020");
        var trig = Add(w, new Trigger(), "GState010");
        trig.SetCollision(true, false, false);
        w.BeginPlay();
        Assert.True(inState.bInCurrentGameState);
        Assert.False(otherState.bInCurrentGameState);
        Assert.True(noToken.bInCurrentGameState);
        Assert.False(excluded.bInCurrentGameState);
        Assert.False(excludedNoToken.bInCurrentGameState);
        // Engine.Triggers.OnResolveGameState: hidden, no collision, Trigger disabled
        Assert.False(trig.bInCurrentGameState);
        Assert.True(trig.bHidden);
        Assert.False(trig.bCollideActors);
        // Its Disable('Trigger') happens before BeginPlay; SetInitialState's GotoState then resets the probe mask
        // (UObject::GotoState), as in the original's LoadMap order — so it is probing again here.
    }

    [Fact]
    public void NoScreeningWithoutAValidState()
    {
        foreach (var state in new[] { "None", "GSTATE999" })
        {
            var w = Empty(79);
            Player(w, state);
            var a = Add(w, new Actor(), "GState010");
            w.BeginPlay();
            Assert.True(a.bInCurrentGameState);
        }
        // HP1 (v76): never screened, even with a valid HP2-style state
        var w1 = Empty(76);
        Player(w1, "GSTATE020");
        var b = Add(w1, new Actor(), "GState010");
        w1.BeginPlay();
        Assert.True(b.bInCurrentGameState);
    }

    [Fact]
    public void CommandLineGameStateReplacesTheCurrentOne()
    {
        var w = Empty(79);
        var p = Player(w, "GSTATE000");
        w.CommandLineGameState = "gstate010";
        var a = Add(w, new Actor(), "GState010");
        var b = Add(w, new Actor(), "GState000");
        w.BeginPlay();
        Assert.Equal("GSTATE010", p.CurrentGameState);
        Assert.True(a.bInCurrentGameState);
        Assert.False(b.bInCurrentGameState);
    }

    [Fact]
    public void SetGameStateAndMasterListTokens()
    {
        var p = new PlayerPawn { GameStateMasterList = Master };
        Assert.Equal("GSTATE010", p.GetGameStateMasterListToken(1));
        Assert.Equal("GSTATE030", p.GetGameStateMasterListToken(3));
        Assert.Equal("", p.GetGameStateMasterListToken(4));
        Assert.Equal("", p.GetGameStateMasterListToken(26));
        Assert.False(p.SetGameState("GState01"));
        Assert.True(p.SetGameState("gstate020"));
        Assert.Equal("GSTATE020", p.CurrentGameState);
        Assert.True(p.SetGameState("GSTATE020"));
        Assert.False(p.SetGameState("GSTATE999"));
        Assert.Equal("GSTATE020", p.CurrentGameState);
        Assert.True(p.InLumosRadius(new Vector(500f, 0f, 0f)));
        Assert.False(p.InLumosRadius(new Vector(513f, 0f, 0f)));
    }

    [Fact]
    public void ActorStringHelpers()
    {
        var a = new Actor();
        Assert.Equal("b", a.ParseDelimitedString("a,b,c", ",", 2));
        Assert.Equal("b,c", a.ParseDelimitedString("a,b,c", ",", 2, true));
        Assert.Equal("c", a.ParseDelimitedString("a,b,c", ",", 3));
        Assert.Equal("", a.ParseDelimitedString("a,b,c", ",", 5));
        var v = a.ComputeTrajectoryByTime(Vector.Zero, new Vector(100f, 0f, 0f), 2f, -950f);
        Assert.Equal(50f, v.X);
        Assert.Equal(950f, v.Z);
        Assert.True(a.IsOSVer2kOrXP());
        Assert.False(a.IsSoftwareRendering());
        Assert.False(a.GetCurrentKeyState(32));
    }

    static Actor Oval(World w, ECollideType ct, float radius, float width, float height, int yaw = 0)
    {
        var a = Add(w, new Actor());
        a.CollideType = ct;
        a.CollisionRadius = radius;
        a.CollisionWidth = width;
        a.CollisionHeight = height;
        a.Rotation = new Rotator(0, yaw, 0);
        return a;
    }

    [Fact]
    public void AlignedOvalUsesWidthAlongXAndRadiusAlongY()
    {
        var w = Empty(79);
        var a = Oval(w, ECollideType.CT_AlignedOvalCylinder, 20f, 100f, 50f);
        var r = CheckResult.NoHit;
        Assert.False(w.ActorPointCheck(a, ref r, new Vector(90f, 0f, 0f), Vector.Zero));   // inside along X (width 100)
        Assert.True(w.ActorPointCheck(a, ref r, new Vector(0f, 30f, 0f), Vector.Zero));    // outside along Y (radius 20)
        Assert.True(w.ActorPointCheck(a, ref r, new Vector(0f, 0f, 60f), Vector.Zero));    // above (no KW Z offset)
        Assert.True(w.ActorPointCheck(a, ref r, new Vector(80f, 15f, 0f), Vector.Zero));   // (0.8)²+(0.75)² > 1
        // a line along X stops at the ellipse's X extreme, normal −X
        r = CheckResult.NoHit;
        Assert.False(w.ActorLineCheck(a, ref r, new Vector(0f, 0f, 0f), new Vector(-300f, 0f, 0f), Vector.Zero, 0));
        _o.WriteLine($"hit {r.Location} n {r.Normal} t {r.Time}");
        Assert.InRange(r.Location.X, -100.5f, -99.5f);
        Assert.InRange(r.Normal.X, -1.0001f, -0.999f);
        // bounding box ±(W, R, H)
        a.GetCollisionBoundingBox(out var mn, out var mx);
        Assert.Equal(new Vector(-100f, -20f, -50f), mn);
        Assert.Equal(new Vector(100f, 20f, 50f), mx);
        // degenerate (width 0) never collides
        a.CollisionWidth = 0f;
        Assert.True(w.ActorPointCheck(a, ref r, Vector.Zero, Vector.Zero));
    }

    [Fact]
    public void OrientedOvalTurnsWithTheActor()
    {
        var w = Empty(79);
        var a = Oval(w, ECollideType.CT_OrientedOvalCylinder, 20f, 100f, 50f, 16384); // long axis now along Y
        var r = CheckResult.NoHit;
        Assert.False(w.ActorPointCheck(a, ref r, new Vector(0f, 90f, 0f), Vector.Zero));
        Assert.True(w.ActorPointCheck(a, ref r, new Vector(90f, 0f, 0f), Vector.Zero));
        r = CheckResult.NoHit;
        Assert.False(w.ActorLineCheck(a, ref r, Vector.Zero, new Vector(0f, -300f, 0f), Vector.Zero, 0));
        Assert.InRange(r.Location.Y, -100.5f, -99.5f);
        Assert.InRange(r.Normal.Y, -1.0001f, -0.999f);
        a.GetCollisionBoundingBox(out var mn, out var mx);
        Assert.InRange(mx.Y, 99.9f, 100.1f);
        Assert.InRange(mx.X, 19.9f, 20.1f);
    }

    [Fact]
    public void OrientedCylinderIsOrientedOnlyInV79()
    {
        foreach (int version in new[] { 76, 79 })
        {
            var w = Empty(version);
            var a = Oval(w, ECollideType.CT_OrientedCylinder, 20f, 0f, 100f);
            a.Rotation = new Rotator(16384, 0, 0); // pitched 90°: the cylinder lies along X
            var r = CheckResult.NoHit;
            bool free = w.ActorPointCheck(a, ref r, new Vector(90f, 0f, 0f), Vector.Zero);
            Assert.Equal(version == 76, free); // HP1: aligned (radius 20 along X) → free; HP2: lying → hit
        }
    }

    /// <summary>An HP2 hub loads with the HP2 rule set: v79 world, screened by the GState that travel would carry.</summary>
    [SkippableFact]
    public void HubIsScreenedByGameState()
    {
        var game = TestData.RequireHP2();
        var w = LevelLoader.Load(game.Packages, Hp2ScaffoldTests.Registry(), "Grandstaircase_hub", Hp2Classes.CreateResolver());
        Assert.True(w.IsKwV79);
        PlayerPawn player = null;
        foreach (var a in w.Actors) if (a is Pawn p && p.bIsPlayer) { player = p as PlayerPawn; break; }
        Assert.NotNull(player);
        Assert.Equal(25, player.TotalGameStateTokens);
        Assert.StartsWith("GSTATE000,", player.GameStateMasterList);
        player.CurrentGameState = "GSTATE020"; // stands in for the travel restore of the original's LoadMap
        w.BeginPlay();
        int outOf = 0, hidden = 0;
        foreach (var a in w.Actors)
        {
            if (!a.bInCurrentGameState) outOf++;
            if (a is Triggers && !a.bInCurrentGameState && a.bHidden && !a.bCollideActors) hidden++;
        }
        _o.WriteLine($"{w.Actors.Count} actors, {outOf} outside GSTATE020, {hidden} screened triggers");
        Assert.True(outOf > 50);
        Assert.True(hidden > 0);
    }
}
