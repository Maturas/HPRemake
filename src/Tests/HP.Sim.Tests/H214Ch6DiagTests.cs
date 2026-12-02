using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;

namespace HP.Sim.Tests;

/// <summary>
/// H2.14 §4 (hp2ch6) diagnostics for the Ch6 course's connecting walks (test tools; skipped without their env).
/// </summary>
[Collection(nameof(H213StoryAlone))]
public class H214Ch6DiagTests
{
    /// <summary>
    /// Floor layers along lines (env H214_SLICE="x0,y0@x1,y1@step@zTop@zBottom", several joined by '#'): at each point every
    /// upward-facing surface from zTop down to zBottom (world and movers), skipping solid. Optionally after a route
    /// (H214_ROUTE with the course player, H214_START=x,y,z,yaw teleport at frame 60, H214_FRAMES) so moved movers count.
    /// Written to work\hp2extras\H214_OUT (default slice.txt).
    /// </summary>
    [SkippableFact]
    public void DiagSlice()
    {
        var spec = Environment.GetEnvironmentVariable("H214_SLICE");
        Skip.If(string.IsNullOrEmpty(spec), "H214_SLICE not set");
        TestData.RequireHP2();
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        int frames = int.Parse(Environment.GetEnvironmentVariable("H214_FRAMES") ?? "40");
        var pilot = new CoursePlayer(Environment.GetEnvironmentVariable("H214_ROUTE") ?? "@wait 1");
        var start = Environment.GetEnvironmentVariable("H214_START");
        var din = new DeviceInput();
        var r = H24TransitionTests.Leg("Ch6WizardCard", H214WizardCardTests.From("GSTATE170", "Grandstaircase_hub"), 0, frames, null, null, null,
            f => new List<DeviceInput> { din }, (run, f) =>
            {
                din = new DeviceInput();
                var h = (harry)run.Host.PawnOf(0);
                if (f == 1) { h.bFraserMode = true; foreach (var sp in H214WizardCardTests.StorySpells) h.AddToSpellBook(sp); }
                if (start != null && f == 60)
                {
                    var s = start.Split(',').Select(x => float.Parse(x, ci)).ToArray();
                    H23WillowTests.Teleport(h, s[0], s[1], s[2], (int)s[3]);
                }
                if (h.CutNotifyActor != null && f % 8 == 0) { din.Buttons = DeviceButtons.SkipCutScene; din.Pressed = DeviceButtons.SkipCutScene; }
                pilot.Think(run.World, h, f, ref din);
            });
        var lv = r.World.Actors.First(x => x != null).XLevel;
        var flags = HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers;
        var sb = new System.Text.StringBuilder();
        foreach (var one in spec.Split('#', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = one.Split('@');
            float[] a = p[0].Split(',').Select(s => float.Parse(s, ci)).ToArray(), b = p[1].Split(',').Select(s => float.Parse(s, ci)).ToArray();
            float step = float.Parse(p[2], ci), top = float.Parse(p[3], ci), bottom = float.Parse(p[4], ci);
            float len = MathF.Sqrt((b[0] - a[0]) * (b[0] - a[0]) + (b[1] - a[1]) * (b[1] - a[1]));
            sb.AppendLine($"== slice {one}");
            for (float d = 0; d <= len + 0.1f; d += step)
            {
                float x = a[0] + (b[0] - a[0]) * d / MathF.Max(len, 1f), y = a[1] + (b[1] - a[1]) * d / MathF.Max(len, 1f);
                var layers = new List<string>();
                float z = top;
                int guard = 0;
                while (z > bottom && guard++ < 200)
                {
                    lv.SingleLineCheck(out var hit, null, new Vector(x, y, bottom), new Vector(x, y, z), flags, Vector.Zero);
                    if (!(hit.Time < 1f)) break;
                    if (hit.Location.Z >= z - 1f) { z -= 4f; continue; }   // in solid: step down
                    if (hit.Normal.Z > 0.7f)
                        layers.Add(FormattableString.Invariant($"{hit.Location.Z:0}{(hit.Actor is Mover m ? "(" + m.ObjectName + ")" : "")}"));
                    z = hit.Location.Z - 4f;
                    // through the solid under the surface
                    while (z > bottom)
                    {
                        lv.SingleLineCheck(out var h2, null, new Vector(x, y, z - 4f), new Vector(x, y, z), flags, Vector.Zero);
                        if (!(h2.Time < 1f) || h2.Location.Z < z - 1f) break;
                        z -= 4f;
                    }
                }
                sb.AppendLine(FormattableString.Invariant($"({x:0},{y:0}): {string.Join(" ", layers)}"));
            }
        }
        sb.Insert(0, string.Join("\n", pilot.Log) + "\n----\n");
        File.WriteAllText(Path.Combine(TestData.Work("hp2extras"), Environment.GetEnvironmentVariable("H214_OUT") ?? "slice.txt"), sb.ToString());
    }
}
