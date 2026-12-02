using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>FURL (Engine.dll!0x2540): Protocol, Host, Map, Portal (FString), Op (TArray&lt;FString&gt;), Port(i32), Valid(i32).</summary>
    public sealed class LevelUrl
    {
        public string Protocol, Host, Map, Portal;
        public string[] Options;
        public int Port, Valid;

        public static LevelUrl Read(UReader r)
        {
            var u = new LevelUrl { Protocol = r.FString(), Host = r.FString(), Map = r.FString(), Portal = r.FString() };
            int n = r.Index();
            if (n < 0 || n > r.Remaining) throw new UFormatException($"bad FURL option count {n}");
            u.Options = new string[n];
            for (int i = 0; i < n; i++) u.Options[i] = r.FString();
            u.Port = r.I32();
            u.Valid = r.I32();
            return u;
        }

        public override string ToString() => $"{Protocol}://{Host}/{Map}{(Portal.Length > 0 ? "#" + Portal : "")}{(Options.Length > 0 ? "?" + string.Join("?", Options) : "")}";
    }

    /// <summary>
    /// FReachSpec (Engine.dll!0xb3410): Distance(i32), Start(obj), End(obj), CollisionRadius(i32),
    /// CollisionHeight(i32), ReachFlags(i32), bPruned(u8). Navigation edges between NavigationPoints.
    /// </summary>
    public struct ReachSpec
    {
        public int Distance, Start, End, CollisionRadius, CollisionHeight, ReachFlags;
        public byte bPruned;
    }

    /// <summary>
    /// ULevel export (one per map, named "MyLevel").
    /// ULevelBase::Serialize (Engine.dll!0x27bb): UObject properties; Actors as Num(i32), Max(i32), Num x obj;
    /// URL (FURL). The NetDriver/DemoRecDriver refs are only serialised for GC (neither loading nor saving).
    /// ULevel::Serialize (Engine.dll!0x1208): Model(obj), ReachSpecs (TArray&lt;FReachSpec&gt;), TimeSeconds(f32),
    /// FirstDeleted(obj), TextBlocks[16](obj), then TravelInfo: v&gt;=63 a TMap&lt;FString,FString&gt;
    /// (compact count + key/value pairs, Engine.dll!0xb30a0); v61/62 two TArray&lt;FString&gt; (keys, values).
    /// </summary>
    public sealed class Level
    {
        public Package Package { get; private set; }
        public ExportEntry Export { get; private set; }
        public PropertyList Properties { get; private set; }

        /// <summary>Actor references in level order (0 = deleted slot). Slot 0 is the LevelInfo, slot 1 the builder brush.</summary>
        public int[] ActorRefs;
        public int ActorMax;
        public LevelUrl Url;
        /// <summary>The level's BSP (the result of CSG over all brushes); every other Model belongs to a brush actor.</summary>
        public int ModelRef;
        public ReachSpec[] ReachSpecs;
        public float TimeSeconds;
        public int FirstDeleted;
        public int[] TextBlocks = new int[16];
        public List<KeyValuePair<string, string>> TravelInfo = new List<KeyValuePair<string, string>>();
        public int Leftover;

        public static Level Read(Package pkg, ExportEntry e)
        {
            var l = new Level { Package = pkg, Export = e };
            l.Properties = ObjectReader.ReadObject(pkg, e, out var r);

            int num = r.I32();
            l.ActorMax = r.I32();
            if (num < 0 || num > r.Remaining) throw new UFormatException($"{pkg.Name}: bad actor count {num}");
            l.ActorRefs = new int[num];
            for (int i = 0; i < num; i++) l.ActorRefs[i] = r.Index();
            l.Url = LevelUrl.Read(r);

            l.ModelRef = r.Index();
            int n = 0;
            // UE2 (HP3 v129): ReachSpecs are UObjects of their own (class ReachSpec), not an array in ULevel; the rest of
            // the layout is UE1's (verified on all HP3 maps: the export ends after TravelInfo, H3.0).
            if (pkg.Version < Script.ScriptObjectReader.UE2Version) n = r.Index();
            if (n < 0 || (long)n * 19 > r.Remaining) throw new UFormatException($"{pkg.Name}: bad ReachSpec count {n}");
            l.ReachSpecs = new ReachSpec[n];
            for (int i = 0; i < n; i++)
            {
                ReachSpec s;
                s.Distance = r.I32();
                s.Start = r.Index();
                s.End = r.Index();
                s.CollisionRadius = r.I32();
                s.CollisionHeight = r.I32();
                s.ReachFlags = r.I32();
                s.bPruned = r.U8();
                l.ReachSpecs[i] = s;
            }
            l.TimeSeconds = r.F32();
            l.FirstDeleted = r.Index();
            for (int i = 0; i < 16; i++) l.TextBlocks[i] = r.Index();

            if (pkg.Version >= 63)
            {
                n = r.Index();
                for (int i = 0; i < n; i++)
                    l.TravelInfo.Add(new KeyValuePair<string, string>(r.FString(), r.FString()));
            }
            else if (pkg.Version > 60)
            {
                n = r.Index();
                var keys = new string[n];
                for (int i = 0; i < n; i++) keys[i] = r.FString();
                int m = r.Index();
                var vals = new string[m];
                for (int i = 0; i < m; i++) vals[i] = r.FString();
                for (int i = 0; i < Math.Min(n, m); i++) l.TravelInfo.Add(new KeyValuePair<string, string>(keys[i], vals[i]));
            }
            l.Leftover = r.Remaining;
            return l;
        }
    }
}
