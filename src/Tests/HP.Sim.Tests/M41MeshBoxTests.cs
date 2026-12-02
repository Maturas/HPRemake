using HP.Game.HP1;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Actor.GetWorldCollisionBox(bUseMesh) takes the mesh's bounding box placed in the world (AActor::
/// execGetWorldCollisionBox Engine.dll!0x10a630 → USkeletalMesh::GetCollisionBoundingBox(Owner, 1) !0x11b560).
/// Checked against the original's spell symbol spawn in tut3_chest (frame 262: Target.LockOn → DrawSpellFX on
/// bronzechest3, Harry's yaw 9592).
/// </summary>
public class M41MeshBoxTests
{
    readonly ITestOutputHelper _o;
    public M41MeshBoxTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void ChestSymbolSpawnsWhereTheOriginalsDoes()
    {
        var w = M41SystemsTests.LoadTut3(out _);
        var chest = w.FindActor("bronzechest3");
        var box = chest.GetWorldCollisionBox(true);
        // HPBase.Target.seeking.LockOn / DrawSpellFX arithmetic on that box
        var centre = (box.Max - box.Min) / 2f + box.Min + chest.CentreOffset;
        float depth = System.Math.Abs(box.Max.X - box.Min.X), width = System.Math.Abs(box.Max.Y - box.Min.Y) * chest.SizeModifier;
        var spawn = centre - Coords.FromRotation(new Rotator(0, 9592, 0)).XAxis * (depth / 2f);
        _o.WriteLine($"box {box.Min} {box.Max} width={width} depth={depth} spawn={spawn}");
        // tut3_chest_events.csv frame 262: spawn SpellShape_Aloh0 at (-4650.46436, -4173.30908, 477.74646)
        Assert.InRange(spawn.X, -4650.47f, -4650.45f);
        Assert.InRange(spawn.Y, -4173.32f, -4173.30f);
        Assert.InRange(spawn.Z, 477.74f, 477.75f);
        // the mesh box of the turned chest is wider than its cylinder (2 × 31.43)
        Assert.True(width > 2f * chest.CollisionRadius + 10f);
    }

    [SkippableFact]
    public void BoxFollowsThePrimitive()
    {
        var w = M41SystemsTests.LoadTut3(out var h);
        var chest = w.FindActor("bronzechest3");
        // CT_Shape: GetPrimitive() is the mesh as well
        var a = chest.GetWorldCollisionBox(true);
        var b = chest.GetWorldCollisionBox(false);
        Assert.Equal(a.Min, b.Min);
        Assert.Equal(a.Max, b.Max);
        // a cylinder actor without bUseMesh: Location ± (R, R, H)
        var c = h.GetWorldCollisionBox(false);
        Assert.Equal(h.Location.X - h.CollisionRadius, c.Min.X, 3);
        Assert.Equal(h.Location.Z + h.CollisionHeight, c.Max.Z, 3);
    }
}
