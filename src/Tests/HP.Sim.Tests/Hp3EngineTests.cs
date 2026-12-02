using HP.Game.HP3;
using HP.Sim;
using HP.Sim.Collision;
using HP.Sim.Engine;
using Unreal.Formats.Script;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.1b: the KW-UE2 engine layer on the HP3 maps (docs/milestones/H3.1.md): static-mesh and terrain collision, physics
/// volumes, the Controller/Pawn split and the UE2 walking/falling physics. Skips without HP3\.
/// </summary>
public class Hp3EngineTests
{
    readonly ITestOutputHelper _o;
    public Hp3EngineTests(ITestOutputHelper o) { _o = o; }

    static World Load(string map, out SimHost host)
    {
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map, cutScenes: false);
        w.BeginPlay();
        host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        Assert.True(host.AddPlayer(0));
        return w;
    }

    /// <summary>The collision tree of every static mesh used on three maps: each node holds one triangle, every
    /// triangle is reached from the root through the front/back/coplanar links (a triangle straddling a node's plane is
    /// filed on both sides), no cycles, and each node's decompressed bound holds its triangle (within 2 units) — the
    /// node layout read from FUN_10511f60.</summary>
    [SkippableFact]
    public void Hp3StaticMeshCollisionTreesCoverEveryTriangle()
    {
        int meshes = 0, tris = 0, dup = 0;
        foreach (var map in new[] { "HP3_Quidditch", "HP3_InsideHub", "HP3_DarkTower" })
        {
            var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map, cutScenes: false);
            foreach (var m in w.StaticMeshes.Values)
            {
                if (m.Nodes.Length == 0) continue;
                var seen = new int[m.TriangleCount];
                var stack = new Stack<int>();
                stack.Push(0);
                int visited = 0;
                while (stack.Count > 0)
                {
                    int n = stack.Pop();
                    if (n == 0xffff) continue;
                    Assert.InRange(n, 0, m.Nodes.Length - 1);
                    Assert.True(++visited <= m.Nodes.Length, m.Path + ": tree has a cycle");
                    var node = m.Nodes[n];
                    seen[node.Tri]++;
                    for (int k = 0; k < 3; k++)
                    {
                        var v = m.Positions[m.TriV[node.Tri * 3 + k]];
                        const float tol = 2f;
                        Assert.True(v.X >= node.Min.X - tol && v.X <= node.Max.X + tol && v.Y >= node.Min.Y - tol && v.Y <= node.Max.Y + tol
                                    && v.Z >= node.Min.Z - tol && v.Z <= node.Max.Z + tol, $"{m.Path} node {n}: vertex {v} outside {node.Min}..{node.Max}");
                    }
                    stack.Push(node.Front); stack.Push(node.Back); stack.Push(node.Coplanar);
                }
                Assert.True(seen.All(c => c >= 1), m.Path + ": a triangle is not in the tree");
                dup += seen.Count(c => c > 1);
                meshes++; tris += m.TriangleCount;
            }
        }
        _o.WriteLine($"{meshes} meshes, {tris} collision triangles, {dup} in more than one node (straddling a split plane)");
        Assert.True(meshes > 100, meshes.ToString());
    }

    /// <summary>Line and box sweeps straight onto collision triangles hit them where expected (UStaticMesh::LineCheck
    /// through the actor's LocalToWorld), and the point check finds a box placed on a triangle.</summary>
    [SkippableFact]
    public void Hp3StaticMeshLineAndPointChecksHitTheirTriangles()
    {
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), "HP3_Quidditch", cutScenes: false);
        int checkedTris = 0, lineHits = 0, boxHits = 0, pointHits = 0;
        foreach (var a in w.Actors)
        {
            if (a == null || !(w.StaticMeshPrimitive(a) is StaticMeshCollision m) || m.UseSimpleLineCollision) continue;
            var xf = a.LocalToWorldUe2();
            for (int t = 0; t < m.TriangleCount && t < 40; t++)
            {
                var p0 = xf.ToWorld(m.Positions[m.TriV[t * 3]]); var p1 = xf.ToWorld(m.Positions[m.TriV[t * 3 + 1]]); var p2 = xf.ToWorld(m.Positions[m.TriV[t * 3 + 2]]);
                var n = Vector.Cross(p1 - p0, p2 - p0);
                if (n.Size() < 1f) continue;   // degenerate
                n = n.SafeNormal();
                var c = (p0 + p1 + p2) * (1f / 3f);
                checkedTris++;
                foreach (var side in new[] { 1f, -1f })
                {
                    var start = c + n * (50f * side); var end = c - n * (50f * side);
                    var r = CheckResult.NoHit;
                    if (!m.LineCheck(ref r, a, xf, end, start, Vector.Zero)) { lineHits++; Assert.True(r.Time <= 0.5f + 0.01f, $"{a.ObjectName} tri {t}: line hit at {r.Time}"); }
                    r = CheckResult.NoHit;
                    if (!m.LineCheck(ref r, a, xf, end, start, new Vector(2f, 2f, 2f))) boxHits++;
                }
                var pr = CheckResult.NoHit;
                if (!m.PointCheck(ref pr, a, xf, c, new Vector(4f, 4f, 4f))) pointHits++;
            }
            if (checkedTris > 400) break;
        }
        _o.WriteLine($"{checkedTris} triangles, line hits {lineHits}, box hits {boxHits}, point hits {pointHits}");
        Assert.True(checkedTris > 50);
        // Each centroid is crossed from both sides (two-sided walker); at least one of the two sides must hit, and the
        // swept 2-unit box and the point box must touch the triangle.
        Assert.True(lineHits >= checkedTris, $"{lineHits} of {checkedTris}");
        Assert.True(boxHits >= checkedTris * 2 * 95 / 100, $"{boxHits} of {checkedTris * 2}");
        Assert.True(pointHits >= checkedTris * 95 / 100, $"{pointHits} of {checkedTris}");
    }

    /// <summary>HP3_COMC: the player (harry, bIsMainPlayer, possessed by a PlayerController) stands on the terrain.</summary>
    [SkippableFact]
    public void Hp3ComcPlayerStandsOnTerrain()
    {
        var w = Load("HP3_COMC", out var host);
        var harry = host.PlayerPawnOf(0);
        Assert.Equal("harry", harry.ClassName, ignoreCase: true);
        Assert.True(harry.bIsMainPlayer);
        Assert.IsAssignableFrom<PlayerController>(harry.Controller);
        Assert.Equal(3, w.TerrainActors.Count);
        for (int i = 0; i < 120; i++) host.Step(host.Tick, null);
        Assert.Equal(EPhysics.PHYS_Walking, harry.Physics);
        Assert.True(w.TerrainPrimitive(harry.Base) != null, "base " + harry.Base);
        w.SingleLineCheck(out var hit, harry, harry.Location - new Vector(0, 0, 200), harry.Location, TraceFlags.World, Vector.Zero);
        Assert.True(w.TerrainPrimitive(hit.Actor) != null, "floor " + hit.Actor);
        Assert.InRange(harry.Location.Z - harry.CollisionHeight - hit.Location.Z, 1.5f, 2.5f);
    }

    /// <summary>
    /// Falling: harry lifted 400 units falls under the default physics volume's gravity (−800, Verlet-integrated
    /// velocity), lands on the floor (processLanded → walking) and keeps walking.
    /// </summary>
    [SkippableFact]
    public void Hp3PlayerFallsUnderVolumeGravityAndLands()
    {
        var w = Load("HP3_Infirmary", out var host);
        var harry = host.PlayerPawnOf(0);
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        Assert.Equal(EPhysics.PHYS_Walking, harry.Physics);
        float floorZ = harry.Location.Z;
        Assert.NotNull(harry.PhysicsVolume);
        Assert.Equal(-800f, harry.PhysicsVolume.Gravity.Z);
        Assert.True(w.FarMoveActor(harry, harry.Location + new Vector(0, 0, 400)));
        harry.SetPhysicsUe2(EPhysics.PHYS_Falling, null, new Vector(0, 0, 1));
        harry.Velocity = Vector.Zero;
        host.Step(host.Tick, null);
        // One tick of fall from rest. H3.2: the hero's KWHeroController has bNotifyApex (default True), so the first
        // falling step with Velocity.Z ≤ 0 is the jump apex (NotifyJumpApex, bJustTeleported): the Verlet velocity is
        // skipped and the half-step velocity g·dt/2 stays (APawn::physFalling); later steps add g·dt.
        Assert.InRange(harry.Velocity.Z, -800f / 60f * 0.6f, -800f / 60f * 0.4f);
        host.Step(host.Tick, null);
        Assert.InRange(harry.Velocity.Z, -800f / 60f * 1.6f, -800f / 60f * 1.4f);
        int ticks = 2;
        while (harry.Physics == EPhysics.PHYS_Falling && ticks < 300) { host.Step(host.Tick, null); ticks++; }
        _o.WriteLine($"landed after {ticks} ticks at z {harry.Location.Z} (floor {floorZ})");
        Assert.Equal(EPhysics.PHYS_Walking, harry.Physics);
        Assert.InRange(harry.Location.Z, floorZ - 1f, floorZ + 1f);
        // Free fall of 400 uu at 800 uu/s²: about 1 s.
        Assert.InRange(ticks, 50, 75);
    }

    /// <summary>
    /// Walking with input through the PlayerController (aBaseY forward): harry accelerates to GroundSpeed on the floor and
    /// is never embedded in level geometry (BSP, static meshes, terrain, blocking volumes) while he walks into walls.
    /// </summary>
    [SkippableTheory]
    [InlineData("HP3_InsideHub")]
    [InlineData("HP3_Quidditch")]
    [InlineData("HP3_COMC")]
    public void Hp3PlayerWalksAndCollides(string map)
    {
        var w = Load(map, out var host);
        var harry = host.PlayerPawnOf(0);
        for (int i = 0; i < 20; i++) host.Step(host.Tick, null);
        var start = harry.Location;
        var fwd = new[] { new DeviceInput { aForward = 1f } };
        float maxSpeed = 0f;
        int embedded = 0;
        for (int i = 0; i < 600; i++)
        {
            // turn 90° (H3.2: the hero moves along its BaseCam's axes; the camera's destination yaw is turned)
            if (i % 150 == 149) { var c = (HP.Game.HP3.kwGame.KWHeroController)harry.Controller; c.Camera.rDestRotation.Yaw += 16384; }
            host.Step(host.Tick, fwd);
            maxSpeed = Math.Max(maxSpeed, new Vector(harry.Velocity.X, harry.Velocity.Y, 0).Size());
            var ext = harry.GetCylinderExtent() * 0.8f;
            if (!w.SinglePointCheck(out var h, harry.Location, ext, 0, w.Level, false)) embedded++;
        }
        float moved = (harry.Location - start).Size2D();
        _o.WriteLine($"{map}: moved {moved}, max speed {maxSpeed}, physics {harry.Physics}, embedded ticks {embedded}");
        Assert.True(moved > 100f, moved.ToString());
        // Velocity = displacement / dt: stepping and sliding down slopes add to the ground speed (COMC terrain ≈ 1.2×).
        Assert.InRange(maxSpeed, harry.GroundSpeed * 0.5f, harry.GroundSpeed * 1.5f);
        Assert.Equal(0, embedded);
    }

    /// <summary>Physics volumes: every map gets its DefaultPhysicsVolume (priority −1000000, gravity −800), and on a
    /// map with placed PhysicsVolume subclasses some actor reports one of them as its volume.</summary>
    [SkippableFact]
    public void Hp3PhysicsVolumesAreAssigned()
    {
        int maps = 0, savedDefault = 0, inside = 0;
        foreach (var map in HP.Coverage.Hp3Report.AllMaps(TestData.RequireHP3()))
        {
            var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map, cutScenes: false);
            bool saved = w.Level.PhysicsVolume is DefaultPhysicsVolume;   // maps saved with their default volume
            w.BeginPlay();
            var def = w.GetDefaultPhysicsVolume();
            Assert.IsType<DefaultPhysicsVolume>(def);
            Assert.Same(def, w.Level.PhysicsVolume);
            Assert.Equal(-800f, def.Gravity.Z);
            if (saved) savedDefault++; else Assert.Equal(-1000000, def.Priority);
            Assert.Single(w.Actors.Where(a => a is DefaultPhysicsVolume && !a.bDeleteMe && a == w.Level.PhysicsVolume));
            // A point a placed volume contains reports it, or a volume of at least its priority.
            foreach (var v in w.Actors.OfType<PhysicsVolume>().Where(v => !(v is DefaultPhysicsVolume) && v.BrushModel != null))
                if (v.Encompasses(v.Location))
                {
                    var pv = w.GetPhysicsVolume(v.Location);
                    Assert.True(pv == v || pv.Priority >= v.Priority, map + " " + v.ObjectName.Text);
                    inside++;
                }
            maps++;
        }
        _o.WriteLine($"{maps} maps, {savedDefault} saved with a DefaultPhysicsVolume, {inside} placed volumes contain their own location");
        Assert.True(inside > 0);
    }

    /// <summary>The UE2 layer stays out of HP1 worlds: an HP1 map loads with no UE2 content and its pawns keep the UE1 rules.</summary>
    [SkippableFact]
    public void Hp1WorldsDoNotUseTheUe2Layer()
    {
        var w = HP.Game.HP1.Hp1Classes.LoadLevel(TestData.RequireHP1(), ClassRegistry.Load(TestData.RequireHP1()), "Lev_Tut1");
        Assert.False(w.IsUE2);
        Assert.Empty(w.StaticMeshes);
        Assert.Empty(w.TerrainActors);
        Assert.All(w.Actors.Where(a => a != null), a => { Assert.False(a.bWorldGeometry); Assert.True(a.StaticMesh.IsNone); Assert.Null(a.PhysicsVolume); });
    }
}
