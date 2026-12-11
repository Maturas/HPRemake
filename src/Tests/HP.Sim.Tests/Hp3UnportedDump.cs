using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace HP.Sim.Tests;

/// <summary>
/// H3.CHK tooling (not a test): with HP_HP3_UNPORTED_DUMP=&lt;file&gt; set, the HP3 unported functions reached by the whole
/// test run (HP.Game.HP3.Unported.Calls, every test together) are written to that file when the test process exits —
/// used to find the original's sound/animation calls a play-through reaches but the port does not run (H3.CHK.md).
/// </summary>
static class Hp3UnportedDump
{
    [ModuleInitializer]
    internal static void Init()
    {
        string path = Environment.GetEnvironmentVariable("HP_HP3_UNPORTED_DUMP");
        if (string.IsNullOrEmpty(path)) return;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { File.WriteAllLines(path, HP.Game.HP3.Unported.Calls().Select(kv => $"{kv.Key}\t{kv.Value}")); }
            catch (Exception) { }
        };
    }
}
