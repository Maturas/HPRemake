using Unreal.Formats.Core;
using Unreal.Formats.Script;
using Unreal.Formats.Script.Decompiler;

namespace Unreal.Formats.Tests;

/// <summary>
/// H2.0 step 1 (docs/milestones/H2.0.md): the decompiler is validated where source and bytecode both exist — every HP1
/// class (v76) and HP2's Engine/Core/Editor (v79) — statement by statement (DecompilerValidation), then must structure
/// every HP2 body. Floors are set just under the measured values (2026-11-12: HP1 99.92 % statements / 99.41 % exact
/// bodies; HP2 Engine.u 99.93 % / 99.42 %; HP2 6,004 bodies, 1 goto fallback, 0 failures).
/// </summary>
public class DecompilerTests
{
    [SkippableFact]
    public void HP1_decompiled_bodies_match_the_source()
    {
        var reg = ClassRegistry.Load(TestData.RequireHP1());
        var r = DecompilerValidation.Run(reg, reg.Classes);
        Assert.True(r.Bodies.Count >= 4500, r.ToString());
        Assert.True(r.NoSource.Count <= 10, string.Join(", ", r.NoSource));
        Assert.True(r.Recall >= 0.998, r.ToString());
        Assert.True(r.Precision >= 0.998, r.ToString());
        Assert.True(r.ExactRate >= 0.99, r.ToString());
        Assert.Equal(0, r.Stats.Failed);
        Assert.True(r.Stats.Fallbacks <= 2, r.Stats.ToString());
    }

    [SkippableFact]
    public void HP2_engine_source_matches_and_every_body_is_structured()
    {
        var reg = ClassRegistry.Load(TestData.RequireHP2());
        var withSource = reg.Classes.Where(c => c.Package.Name is "Engine" or "Core" or "Editor").ToList();
        var r = DecompilerValidation.Run(reg, withSource);
        Assert.True(r.Bodies.Count >= 1200, r.ToString());
        Assert.True(r.Recall >= 0.998, r.ToString());
        Assert.True(r.ExactRate >= 0.99, r.ToString());

        var cd = new ClassDecompiler(reg);
        foreach (var c in reg.Classes) Assert.NotEmpty(cd.Class(c));
        Assert.Equal(1749, cd.Stats.Classes);
        Assert.Equal(0, cd.Stats.Failed);
        Assert.True(cd.Stats.Functions + cd.Stats.StateCodes >= 6000, cd.Stats.ToString());
        Assert.True(cd.Stats.Fallbacks <= 2, cd.Stats.ToString());
    }

    /// <summary>
    /// H3.0 step 1 (docs/milestones/H3.0.md): UE2 v129. Engine/Core/Editor keep their source (2026-11-13: 1,483 bodies,
    /// 99.95 % statements, 99.60 % exact); all 12 script packages decompile (1,685 classes, 7,673 bodies, 3 goto
    /// fallbacks, 0 failures) and every class default decodes (UE2 tagged structs, delegates).
    /// </summary>
    [SkippableFact]
    public void HP3_engine_source_matches_and_every_body_is_structured()
    {
        var reg = ClassRegistry.Load(TestData.RequireHP3());
        var withSource = reg.Classes.Where(c => c.Package.Name is "Engine" or "Core" or "Editor").ToList();
        var r = DecompilerValidation.Run(reg, withSource);
        Assert.True(r.Bodies.Count >= 1480, r.ToString());
        Assert.True(r.Recall >= 0.998, r.ToString());
        Assert.True(r.Precision >= 0.998, r.ToString());
        Assert.True(r.ExactRate >= 0.99, r.ToString());

        var cd = new ClassDecompiler(reg);
        int undecodedDefaults = 0;
        foreach (var c in reg.Classes)
        {
            Assert.NotEmpty(cd.Class(c));
            undecodedDefaults += reg.OwnDefaults(c).ErrorCount;
        }
        Assert.Equal(1685, cd.Stats.Classes);
        Assert.Equal(0, cd.Stats.Failed);
        Assert.True(cd.Stats.Functions + cd.Stats.StateCodes >= 7670, cd.Stats.ToString());
        Assert.True(cd.Stats.Fallbacks <= 3, cd.Stats.ToString());
        Assert.Equal(0, undecodedDefaults);

        // UE2 struct defaults are nested tag lists (HGame.HPHeroPawn.default.CameraSetStandard, docs/analysis/HP3.md §4.4).
        var hero = reg.FindClass("HPHeroPawn");
        Assert.NotNull(hero);
        var cam = reg.OwnDefaults(hero).Get("CameraSetStandard") as StructValue;
        Assert.NotNull(cam);
        Assert.Contains(cam.Fields, f => f.Key == "fLookAtDistance" && f.Value.ToText() == "170");
    }

    [Fact]
    public void Source_splitter_normalises_statements()
    {
        var ss = new SourceStatements(new Dictionary<string, string> { ["MAXN"] = "8" }, new Dictionary<string, int> { ["PHYS_Falling"] = 2 });
        var bodies = SourceStatements.Bodies(
            "class A extends B;\nconst MAXN = 8;\nfunction F(int x)\n{\n\tlocal int i;\n\tfor (i=0; i<MAXN; i++)\n\t\tif (Self.X == 1.0) SetPhysics(PHYS_Falling); // c\n" +
            "\tPlaySound(S, 0, [Radius] 3000);\n}\nstate Idle\n{\n\tfunction G();\nBegin:\n\tSleep(1);\n}\n");
        Assert.Equal(new[] { "F", "Idle.<code>" }, bodies.Keys.OrderBy(k => k).ToArray());
        var items = ss.Items(bodies["F"]);
        Assert.Equal(new[] { "i = 0", "while i < 8", "i ++", "if x == 1", "setphysics 2", "playsound s , 0 , 3000" }, items.ToArray());
        Assert.Equal(new[] { "label begin", "sleep 1" }, ss.Items(bodies["Idle.<code>"]).ToArray());
    }
}
