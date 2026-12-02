using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace HP.Game.HP3
{
    /// <summary>
    /// Called by every generated stub (src/Lib/HP.Game.HP3/Generated) whose UnrealScript body is not hand-ported yet.
    /// Inert for the simulation; records which original functions were reached (docs/specs/scaffold.md). Same contract
    /// as HP.Game.HP1.Unported, kept per game so HP1, HP2 and HP3 runs do not mix their records.
    /// </summary>
    public static class Unported
    {
        static readonly ConcurrentDictionary<string, int> _calls = new ConcurrentDictionary<string, int>();

        /// <summary>Records a call of the unported function <paramref name="where"/> ("Package.Class[.State].Function").</summary>
        public static void Call(string where) => _calls.AddOrUpdate(where, 1, (_, n) => n + 1);

        /// <summary>Unported functions reached so far with their call counts, sorted by name.</summary>
        public static List<KeyValuePair<string, int>> Calls() => _calls.ToArray().OrderBy(kv => kv.Key, System.StringComparer.Ordinal).ToList();   // ToArray: an atomic snapshot (tests run in parallel)

        public static void Reset() => _calls.Clear();
    }
}
