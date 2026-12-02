using HP.Sim.Engine;

namespace HP.Sim.Collision
{
    /// <summary>FCheckResult (UnLevel.h): Actor, Location, Normal, Primitive, Time, Item.</summary>
    public struct CheckResult
    {
        public Actor Actor;
        public Vector Location;
        public Vector Normal;
        /// <summary>The BSP that was hit (null for actor primitives).</summary>
        public BspModel Primitive;
        public float Time;
        /// <summary>BSP node index of the hit (INDEX_NONE = -1).</summary>
        public int Item;

        /// <summary>FCheckResult(1.0): Time = 1, Item = -1, everything else zero.</summary>
        public static CheckResult NoHit => new CheckResult { Time = 1f, Item = -1 };
        public override string ToString() => $"Time={Time:R} Actor={Actor} Loc={Location} N={Normal} Item={Item}";
    }

    /// <summary>UE1 ETraceFlags as used by HP1 ULevel::SingleLineCheck (Engine.dll!0xabe60).</summary>
    public static class TraceFlags
    {
        /// <summary>Accept blocking actors (HP1 tests IsBlockedBy, stock UT tests IsA(Pawn)).</summary>
        public const uint Pawns = 0x01;
        public const uint Movers = 0x02;
        public const uint Level = 0x04;
        public const uint ZoneChanging = 0x08;
        /// <summary>Accept non-blocking actors.</summary>
        public const uint Others = 0x10;
        public const uint AllColliding = Pawns | Movers | Level | Others;
        public const uint World = Movers | Level;
        public const uint AllBlocking = Pawns | Movers | Level;
    }
}
