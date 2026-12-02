using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace HP.Game.HP1
{
    /// <summary>
    /// Called by every generated stub (src/Lib/HP.Game.HP1/Generated) whose UnrealScript body is not hand-ported yet.
    /// It does nothing to the simulation (so unported code is inert); it only records which original functions were
    /// reached, so tests and tools can list what a scenario still needs (docs/specs/scaffold.md).
    /// </summary>
    public static class Unported
    {
        static readonly ConcurrentDictionary<string, int> _calls = new ConcurrentDictionary<string, int>();
        static readonly AsyncLocal<ConcurrentDictionary<string, int>> _scope = new AsyncLocal<ConcurrentDictionary<string, int>>();

        /// <summary>Records a call of the unported function <paramref name="where"/> ("Package.Class[.State].Function").</summary>
        public static void Call(string where)
        {
            _calls.AddOrUpdate(where, 1, (_, n) => n + 1);
            _scope.Value?.AddOrUpdate(where, 1, (_, n) => n + 1);
        }

        /// <summary>Unported functions reached so far with their call counts, sorted by name (process-wide).</summary>
        public static List<KeyValuePair<string, int>> Calls() => Sorted(_calls);

        public static void Reset() => _calls.Clear();

        /// <summary>
        /// Starts recording the calls made on this execution flow only (tests running in parallel do not see each
        /// other's calls); read them with <see cref="Scope.Calls"/>, end with Dispose.
        /// </summary>
        public static Scope BeginScope() => new Scope();

        public sealed class Scope : IDisposable
        {
            readonly ConcurrentDictionary<string, int> _own = new ConcurrentDictionary<string, int>();
            readonly ConcurrentDictionary<string, int> _prev;
            internal Scope() { _prev = _scope.Value; _scope.Value = _own; }
            public List<KeyValuePair<string, int>> Calls() => Sorted(_own);
            public void Dispose() => _scope.Value = _prev;
        }

        static List<KeyValuePair<string, int>> Sorted(ConcurrentDictionary<string, int> d) =>
            d.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
    }
}
