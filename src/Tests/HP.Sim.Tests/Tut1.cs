using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Levels;
using Unreal.Formats.Script;
using Unreal.Formats.Tests;

namespace HP.Sim.Tests;

/// <summary>Loads Lev_Tut1 from the player's HP1 data (tests skip when it is absent).</summary>
public static class Tut1
{
    static readonly Lazy<ClassRegistry> _reg = new(() => ClassRegistry.Load(TestData.RequireHP1()));

    public static ClassRegistry Registry() { TestData.RequireHP1(); return _reg.Value; }

    /// <summary>A fresh Lev_Tut1 world (begun). Harry (class harry) becomes a stock Engine.PlayerPawn unless overridden.</summary>
    public static World Load(ClassResolver resolver = null)
    {
        var game = TestData.RequireHP1();
        var w = LevelLoader.Load(game.Packages, Registry(), "Lev_Tut1", resolver);
        w.BeginPlay();
        return w;
    }

    public static PlayerPawn Harry(World w) => (PlayerPawn)w.FindActor("harry0");

    /// <summary>Harry's position at the start of the tutorial run trace (work/ref/hp1/traces/tut1_run_jump_1.csv frame 3481).</summary>
    public static readonly Vector StartLocation = new(-658.231934f, -1185.72034f, -291.5f);
    public const int StartYaw = -21830;

    /// <summary>Possesses Harry with player 0 in state PlayerWalking at the trace start.</summary>
    public static PlayerPawn Possess(World w, Vector loc, int yaw)
    {
        var h = Harry(w);
        h.PlayerIndex = 0;
        w.FarMoveActor(h, loc, false, true);
        h.Rotation = new Rotator(0, yaw, 0);
        h.ViewRotation = h.Rotation;
        h.DesiredRotation = h.Rotation;
        h.Velocity = Vector.Zero;
        h.Acceleration = Vector.Zero;
        h.GotoState("PlayerWalking");
        h.SetPhysics(EPhysics.PHYS_Walking);
        return h;
    }
}
