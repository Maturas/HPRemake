using HP.Coverage;
using HP.Game.HP1;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.13 (hp1final, docs/milestones/M4.13.md): regression checks for HP1 owner feedback items fixed earlier without a test.
/// </summary>
public class M413FeedbackTests
{
    readonly ITestOutputHelper _o;
    public M413FeedbackTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// K16 (owner 2026-11-13): the UnrealEd viewport cameras saved in Lev_Tut1/Lev_Tut1b (Engine.Camera, the floating
    /// "eye" icon) are hidden after BeginPlay, block and touch nothing and are no spell target (World.BeginPlay).
    /// </summary>
    [SkippableTheory]
    [InlineData("Lev_Tut1")]
    [InlineData("Lev_Tut1b")]
    public void K16_EditorCamerasAreHiddenAndNoTargets(string map)
    {
        var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), map);
        w.BeginPlay();
        var cams = w.Actors.OfType<PlayerPawn>().Where(p => p != null && !p.bDeleteMe && SimHost.IsEditorCamera(p)).ToList();
        _o.WriteLine($"{map}: {cams.Count} editor cameras: {string.Join(", ", cams.Select(c => c.ObjectName.Text))}");
        Assert.True(cams.Count >= 4, $"{map} keeps its UnrealEd cameras ({cams.Count})");
        foreach (var c in cams)
        {
            Assert.True(c.bHidden, c.ObjectName + " hidden");
            Assert.False(c.bProjTarget, c.ObjectName + " no spell target");
            Assert.False(c.bCollideActors || c.bBlockActors || c.bBlockPlayers, c.ObjectName + " no collision");
        }
    }
}
