using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HP.Sim;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Coverage
{
    /// <summary>
    /// Per-class tick cost of a map run with idle players (`--profile Map --from A --to B [--players N]`): the
    /// whole step per tick and each class's share (World.TickTimer, inclusive per actor). Profiling only.
    /// </summary>
    public static class Profile
    {
        public static void Run(GameData game, ClassRegistry reg, string map, int from, int to, int players, int repeat, Action<string> log)
        {
            var w = MapSmoke.Load(game, reg, map);
            w.BeginPlay();
            var host = MapSmoke.Host(w, game.Game);
            for (int slot = 0; slot < players; slot++)
                if (!host.AddPlayer(slot)) throw new InvalidOperationException($"Could not join player {slot + 1} in {map}");
            while (host.Tick < from) host.Step(host.Tick, null);
            var snap = host.Snapshot();
            var perClass = new Dictionary<string, (long T, int N)>(StringComparer.OrdinalIgnoreCase);
            double best = double.MaxValue;
            for (int rep = 0; rep < repeat; rep++)
            {
                if (rep > 0) { host.Restore(snap); }
                perClass.Clear();
                w.TickTimer = (a, t) => { perClass.TryGetValue(a.ClassName, out var v); perClass[a.ClassName] = (v.T + t, v.N + 1); };
                var sw = Stopwatch.StartNew();
                int ticks = 0;
                while (host.Tick < to) { host.Step(host.Tick, null); ticks++; }
                sw.Stop();
                w.TickTimer = null;
                double ms = sw.Elapsed.TotalMilliseconds / ticks;
                log($"run {rep + 1}: {map} ticks {from}..{to}: {ms:0.000} ms/tick (with timing hooks), {w.Actors.Count} actors");
                best = Math.Min(best, ms);
                if (rep == repeat - 1)
                {
                    double f = 1000.0 / Stopwatch.Frequency / ticks;
                    double sum = perClass.Values.Sum(v => v.T) * f;
                    log($"actor ticks total {sum:0.000} ms/tick; by class (ms/tick, actor ticks/tick):");
                    foreach (var kv in perClass.OrderByDescending(k => k.Value.T).Take(30))
                        log($"  {kv.Key,-28} {kv.Value.T * f,8:0.000}  {kv.Value.N / (double)ticks,6:0.0}");
                }
            }
            // untimed
            host.Restore(snap);
            var sw2 = Stopwatch.StartNew();
            int n = 0;
            while (host.Tick < to) { host.Step(host.Tick, null); n++; }
            log($"untimed: {sw2.Elapsed.TotalMilliseconds / n:0.000} ms/tick (best timed {best:0.000})");
        }
    }
}
