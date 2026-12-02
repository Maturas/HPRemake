using System.Linq;
using HP.Game.HP3.HGame;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>H3.5: HGame.HPGenericStudent's random appearance (CustomizeGenericStudent) in HP3_GroundsDADA.</summary>
public class Hp3StudentTests
{
    readonly ITestOutputHelper _o;
    public Hp3StudentTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void ProbeSnapshotDiff()
    {
        Skip.If(System.Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = System.Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_InsideHub";
        var w = HP.Game.HP3.Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map, cutScenes: false);
        w.BeginPlay();
        var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        for (int s = 0; s < 3; s++) host.AddPlayer(s);
        var s12 = w.Actors.OfType<HPGenericStudent>().FirstOrDefault(x => x.ObjectName == "HPGenericStudent12");
        if (s12 != null) _o.WriteLine($"s12 start {s12.Location} state {s12.GetStateName()} phys {s12.Physics} group {s12.Group} inGS {s12.bInCurrentGameState} colA {s12.bCollideActors} colW {s12.bCollideWorld}");
        for (int k = 0; k < 80; k++)
        {
            host.Step(host.Tick, null);
            if (s12 != null && k < 80 && (k % 10 == 0 || s12.bDeleteMe)) _o.WriteLine($"s12 t{k} {s12.Location} state {s12.GetStateName()} phys {s12.Physics} del {s12.bDeleteMe} health {s12.Health} vel {s12.Velocity}");
            if (s12 != null && s12.bDeleteMe) s12 = null;
        }
        var bytes = Snapshot.Save(w);
        var w2 = HP.Game.HP3.Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map, cutScenes: false);
        Snapshot.Restore(w2, bytes);
        var host2 = HP.Coverage.MapSmoke.Host(w2, Unreal.Formats.Core.GameId.HP3);
        var input = new[] { new DeviceInput { aForward = 1f }, new DeviceInput { aStrafe = 1f }, new DeviceInput { aTurn = 1f, aForward = 1f } };
        int steps = int.TryParse(System.Environment.GetEnvironmentVariable("PROBE_STEPS"), out var ps) ? ps : 30;
        for (int k = 0; k < steps; k++) { host.Step(host.Tick, input); host2.Step(host2.Tick, input); }
        bytes = Snapshot.Save(w);
        var b2 = Snapshot.Save(w2);
        foreach (var st in w.Actors.OfType<HPGenericStudent>())
            _o.WriteLine($"student {st.ObjectName} state {st.GetStateName()} at {st.Location} health {st.Health} phys {st.Physics} hidden {st.bHidden} inGS {st.bInCurrentGameState} group {st.Group} colW {st.bCollideWorld} colA {st.bCollideActors} del {st.bDeleteMe}");
        for (int k = 0; k < w.Actors.Count && k < w2.Actors.Count; k++)
        {
            var a1 = w.Actors[k]; var a2 = w2.Actors[k];
            if (a1 == null || a2 == null) continue;
            foreach (var f in a1.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance))
            {
                var t = f.FieldType;
                if (!(t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(Vector) || t == typeof(Rotator) || t == typeof(Name))) continue;
                var v1 = f.GetValue(a1); var v2 = f.GetValue(a2);
                if (!Equals(v1, v2) && f.Name != "FrameVersion")
                {
                    _o.WriteLine($"actor {k} {a1.ObjectName} {a1.GetType().Name}.{f.Name}: {v1} vs {v2}");
                    if (a1 is HP.Game.HP3.kwGame.KWAIController c1 && a2 is HP.Game.HP3.kwGame.KWAIController c2)
                        _o.WriteLine($"  pawn {c1.Pawn?.ObjectName}/{c2.Pawn?.ObjectName} kwpawn {c1.KWPawn?.ObjectName}/{c2.KWPawn?.ObjectName} state {c1.GetStateName()}/{c2.GetStateName()} pawn state {c1.Pawn?.GetStateName()}/{c2.Pawn?.GetStateName()} ticked {c1.bTicked}/{c2.bTicked} idx {w.Actors.IndexOf(c1)}/{w2.Actors.IndexOf(c2)} firstdyn {w.iFirstDynamicActor}/{w2.iFirstDynamicActor} static {c1.bStatic} pawn bInGS {c1.Pawn?.bInCurrentGameState} hidden {c1.Pawn?.bHidden}");
                }
            }
        }
        int i = 0;
        while (i < bytes.Length && i < b2.Length && bytes[i] == b2[i]) i++;
        _o.WriteLine($"len {bytes.Length} vs {b2.Length}, first diff at {i}");
        if (i < bytes.Length)
        {
            string Ctx(byte[] b) => System.Text.Encoding.ASCII.GetString(b, System.Math.Max(0, i - 120), System.Math.Min(200, b.Length - System.Math.Max(0, i - 120))).Replace('\0', '.');
            _o.WriteLine("A: " + Ctx(bytes));
            _o.WriteLine("B: " + Ctx(b2));
        }
    }

    [SkippableFact]
    public void GroundsDada_StudentsCustomised()
    {
        var w = Hp3CutSceneTests.Load("HP3_GroundsDADA", out var host);
        for (int i = 0; i < 10; i++) host.Step(host.Tick, null);
        var students = w.Actors.OfType<HPGenericStudent>().Where(s => !s.bDeleteMe).ToList();
        _o.WriteLine($"students {students.Count}");
        Assert.NotEmpty(students);
        var houses = new System.Collections.Generic.HashSet<HPGenericStudent.EHouse>();
        foreach (var s in students)
        {
            _o.WriteLine($"{s.ObjectName} state {s.GetStateName()} {s.Gender} {s.House} {s.SkinColor} {s.IsPrefect} {s.StudentAge} hair {s.HairStyle}/{s.HairColor} mesh {s.Mesh.Path} " +
                         $"skins [{string.Join(", ", s.MultiSkins.Select(m => m.IsNone ? "-" : m.Path))}] hair actor {s.HairActor?.Mesh.Path} {s.HairActor?.MultiSkins[0].Path} bone {s.HairActor?.AttachmentBone} draw {s.HairActor?.DrawType}");
            Assert.NotEqual(HPGenericStudent.EGender.Gender_Random, s.Gender);
            Assert.NotEqual(HPGenericStudent.EHouse.House_Random, s.House);
            Assert.NotEqual(HPGenericStudent.ESkinColor.SkinColor_Random, s.SkinColor);
            Assert.NotEqual(HPGenericStudent.EIsPrefect.Student_PrefectRandom, s.IsPrefect);
            Assert.StartsWith("HPCharacters_32.Gen", s.Mesh.Path);
            for (int k = 0; k < 7; k++) if (k != 4) Assert.False(s.MultiSkins[k].IsNone, $"{s.ObjectName} skin slot {k}");
            Assert.NotNull(s.HairActor);
            Assert.StartsWith("HPCharacters.Gen", s.HairActor.Mesh.Path);
            Assert.Equal("Body_Head", s.HairActor.AttachmentBone.Text);
            Assert.Same(s, s.HairActor.Base);
            Assert.Equal(EDrawType.DT_Mesh, s.HairActor.DrawType);
            houses.Add(s.House);
        }
        if (students.Count >= 6) Assert.True(houses.Count > 1, "students of more than one house");
    }
}
