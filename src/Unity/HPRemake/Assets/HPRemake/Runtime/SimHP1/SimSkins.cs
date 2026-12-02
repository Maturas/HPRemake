using System;
using System.Collections.Generic;
using HP.Sim.Engine;

namespace HPRemake.Simulation
{
    /// <summary>
    /// An actor's MultiSkins as paths for the presenter (null when none is set), cached per actor and rebuilt only when a
    /// slot changes, so an unchanged actor hands out the same array (owner feedback L11: HP2's spawned students' second skin
    /// slot; H3.5: HP3 keeps UE2 Actor.Skins in MultiSkins — the generic students' random appearance).
    /// </summary>
    public static class SimSkins
    {
        public static string[] Of(Actor a, Dictionary<int, string[]> cache)
        {
            var ms = a.MultiSkins;
            bool any = false;
            if (ms != null) for (int i = 0; i < ms.Length && i < 8; i++) if (!ms[i].IsNone) { any = true; break; }
            if (!any) { if (cache.Count > 0) cache.Remove(a.ActorId); return null; }
            if (cache.TryGetValue(a.ActorId, out var have))
            {
                bool same = true;
                for (int i = 0; i < 8 && same; i++)
                {
                    string want = i < ms.Length && !ms[i].IsNone ? ms[i].Path : null;
                    same = string.Equals(want, have[i], StringComparison.Ordinal);
                }
                if (same) return have;
            }
            var arr = new string[8];
            for (int i = 0; i < 8 && i < ms.Length; i++) arr[i] = ms[i].IsNone ? null : ms[i].Path;
            cache[a.ActorId] = arr;
            return arr;
        }
    }
}
