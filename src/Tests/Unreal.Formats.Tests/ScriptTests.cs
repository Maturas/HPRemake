using Unreal.Formats.Core;
using Unreal.Formats.Script;
using Unreal.Formats.Script.Bytecode;

namespace Unreal.Formats.Tests;

/// <summary>Golden numbers: docs/analysis/HP1.md §3-4 (tools/hp1/validate_script.py, srcdump.py, defaults.py, gestures.py).</summary>
public class ScriptTests
{
    static readonly Lazy<ClassRegistry> _hp1Registry = new(() => ClassRegistry.Load(TestData.RequireHP1()));

    static ClassRegistry HP1Registry()
    {
        TestData.RequireHP1();
        return _hp1Registry.Value;
    }

    static (Dictionary<string, int> ok, List<string> fails) WalkAll(GameData game, TokenTable table = null, IEnumerable<string> only = null)
    {
        var ok = new Dictionary<string, int>();
        var fails = new List<string>();
        foreach (var name in only ?? ClassRegistry.SystemScriptPackages(game))
        {
            var pkg = game.Packages.Get(name);
            foreach (var e in pkg.Exports)
            {
                if (!ScriptObjectReader.IsScriptField(e.ClassName)) continue;
                string key = e.ClassName.EndsWith("Property") ? "Property" : e.ClassName;
                try
                {
                    ScriptObjectReader.Read(pkg, e, table);
                    ok[key] = ok.GetValueOrDefault(key) + 1;
                }
                catch (UFormatException ex) { fails.Add($"{name}.{e.Path}: {ex.Message}"); }
            }
        }
        return (ok, fails);
    }

    /// <summary>HP1.md §4.1: every Class/State/Function/Struct/Const/Enum/Property of the 29 System packages parses,
    /// every script walks to exactly its ScriptSize and every object ends exactly at its export end.</summary>
    [SkippableFact]
    public void HP1_every_script_field_parses_to_its_exact_end()
    {
        var game = TestData.RequireHP1();
        var pkgs = ClassRegistry.SystemScriptPackages(game);
        Assert.Equal(29, pkgs.Count);
        var (ok, fails) = WalkAll(game);
        Assert.Empty(fails);
        // tools/hp1/validate_script.py counts (work/hp1/script_validation.txt)
        Assert.Equal(1247, ok["Class"]);
        Assert.Equal(4888, ok["Function"]);
        Assert.Equal(560, ok["State"]);
        Assert.Equal(63, ok["Struct"]);
        Assert.Equal(115, ok["Const"]);
        Assert.Equal(81, ok["Enum"]);
        Assert.Equal(15505, ok["Property"]);
    }

    /// <summary>COMPARISON.md §2.3: the v79 (HP2) table is shifted, so walking HP1 bytecode with it must fail on 0x38
    /// (Engine.Mover.BumpButton.Bump), while the v76 table parses it.</summary>
    [SkippableFact]
    public void HP1_bytecode_needs_the_v76_token_table()
    {
        var game = TestData.RequireHP1();
        Assert.Same(TokenTable.UE1, TokenTable.ForVersion(76));
        Assert.Equal(TokenOp.GlobalFunction, TokenTable.UE1[0x38]);
        Assert.Equal("IntToFloat", TokenTable.UE1.ConversionName(0x3F));
        Assert.Equal(TokenOp.GlobalFunction, TokenTable.KnowWonderV79[0x39]);
        Assert.Equal("IntToFloat", TokenTable.KnowWonderV79.ConversionName(0x40));
        Assert.Equal(TokenOp.Unknown, TokenTable.KnowWonderV79[0x38]);

        var engine = game.Packages.Get("Engine");
        var bump = engine.FindExport("Mover.BumpButton.Bump", "Function");
        Assert.NotNull(bump);
        var fn = (UFunction)ScriptObjectReader.Read(engine, bump, TokenTable.UE1);
        Assert.Contains(fn.Script.SelectMany(t => t.Walk()), t => t.Op == TokenOp.GlobalFunction && t.Code == 0x38);
        Assert.Throws<UFormatException>(() => ScriptObjectReader.Read(engine, bump, TokenTable.KnowWonderV79));
    }

    /// <summary>HP1.md §4.1: 30 package files (29 .u + Textures\Editor.utx) hold 1259 classes, all with ScriptText.</summary>
    [SkippableFact]
    public void HP1_script_text_for_every_class()
    {
        var game = TestData.RequireHP1();
        var files = ClassRegistry.SystemScriptPackages(game).Select(n => game.Packages.FileOf(n)).ToList();
        files.Add(Path.Combine(PackageSet.FindDirIgnoreCase(game.Root, "Textures"), "Editor.utx"));
        int classes = 0, texts = 0;
        foreach (var f in files)
        {
            var pkg = Package.Load(f);
            var owners = ScriptSource.ReadAll(pkg).Where(t => t.IsClassSource && !t.IsStripped).Select(t => t.Owner)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var e in pkg.ExportsOfClass("Class"))
            {
                classes++;
                if (owners.Contains(e.Name)) texts++;
            }
        }
        Assert.Equal(1259, classes);
        Assert.Equal(1259, texts);

        var reg = HP1Registry();
        string src = ScriptSource.ClassSource(reg.FindClass("mrsnorris").Object);
        Assert.Contains("class mrsnorris extends baseChar;", src);
        Assert.Contains("p.clientmessage(\"targeted\");", src);
    }

    /// <summary>HP1.md §4.2: 1244 classes (unique names), 8823 default tags, 0 decode errors.</summary>
    [SkippableFact]
    public void HP1_class_defaults_decode_without_errors()
    {
        var reg = HP1Registry();
        Assert.Empty(reg.Warnings);
        Assert.Equal(1247, reg.Classes.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int tags = 0, errors = 0;
        foreach (var c in reg.Classes)
        {
            var own = reg.OwnDefaults(c);
            errors += own.ErrorCount;
            if (seen.Add(c.Name)) tags += own.Items.Count;
        }
        Assert.Equal(1244, seen.Count);
        Assert.Equal(8823, tags);
        Assert.Equal(0, errors);
    }

    [SkippableFact]
    public void HP1_default_spot_values()
    {
        var reg = HP1Registry();
        var harry = reg.GetDefaults("Harry");
        Assert.Equal("HarryPotter", harry.Class.Package.Name);
        Assert.Equal(200.0, harry["GroundSpeed"].AsNumber());
        Assert.Equal(245.0, harry["JumpZ"].AsNumber());
        Assert.Equal(0.25, harry["AirControl"].AsNumber());
        Assert.Equal(15.0, harry["CollisionRadius"].AsNumber());
        Assert.Equal(42.0, harry["CollisionHeight"].AsNumber());
        Assert.Equal("Harry", harry.FindEffective("GroundSpeed").SetBy.Name);
        // Inherited, not set by Harry: Engine.Pawn.MaxStepHeight (HP1.md §4.2 "step height 25").
        Assert.Equal("Pawn", harry.FindEffective("MaxStepHeight").SetBy.Name);
        Assert.Contains(harry.Class.Chain(), c => c.FullName == "HPBase.baseHarry");

        var zone = reg.GetDefaults("ZoneInfo");
        Assert.Equal(-512.0, zone["ZoneGravity"]["Z"].AsNumber());
        Assert.Equal(0.0, zone["ZoneGravity"]["X"].AsNumber());

        var rot = reg.GetDefaults("Pawn")["RotationRate"] as StructValue;
        Assert.NotNull(rot);
        Assert.Equal("(Pitch=4096,Yaw=50000,Roll=3072)", rot.ToText());

        var flip = reg.GetDefaults("spellFlip");
        Assert.Equal(600.0, flip["Speed"].AsNumber());
        Assert.Equal("Flipendo", ((StrValue)flip["spellName"]).Value);
        Assert.Equal("HPBase.FlipPattern", ((ObjectValue)flip["Gesture"]).Path);
        Assert.Equal("Gesture", ((ObjectValue)flip["Gesture"]).ClassName);
        Assert.Equal("STY_Translucent", ((ByteValue)flip["Style"]).EnumName);
    }

    /// <summary>Struct and enum names are not globally unique (HP1.md §3). Hub2.QuidditchCrowd declares its own
    /// HouseAffiliation (…, HA_Slytherin, HA_Neutral) while QuidCommentator's ends in HA_NumHouses; the value must use
    /// the enum the property references (tools/hp1/defaults.py resolved by name and printed HA_NumHouses).</summary>
    [SkippableFact]
    public void HP1_enum_and_struct_resolved_through_the_declaring_class()
    {
        var reg = HP1Registry();
        var crowd = reg.GetDefaults("QuidditchCrowd");
        Assert.Equal("HA_Neutral", ((ByteValue)crowd["Affiliation"]).EnumName);

        var structs = reg.Classes.SelectMany(c => c.Structs.Values).GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).ToList();
        Assert.Contains(structs, g => g.Key.Equals("CommentInfo", StringComparison.OrdinalIgnoreCase));
        foreach (var g in structs)
            foreach (var s in g)
                Assert.Same(s, reg.FindStruct(s.Name, s.Owner));
    }

    /// <summary>HP1.md §4.1: HarryPotter.mrsnorris.targeted disassembles to exactly its source statements
    /// (p.clientmessage("targeted"); gotostate('hiss');).</summary>
    [SkippableFact]
    public void HP1_disassembly_matches_source()
    {
        var reg = HP1Registry();
        var hp = TestData.RequireHP1().Packages.Get("HarryPotter");
        var fn = (UFunction)reg.Field(hp, hp.FindExport("mrsnorris.targeted", "Function"));
        Assert.Equal(34, fn.ScriptSize);
        Assert.Equal(26, fn.ScriptDiskSize);
        var lines = new Disassembler(reg).Listing(fn);
        Assert.Equal(new[]
        {
            "L0000  P.ClientMessage(\"targeted\")",
            "L0019  GotoState('hiss')",
            "L0020  return",
        }, lines, StringComparer.OrdinalIgnoreCase);
        var raw = new Disassembler(reg).RawListing(fn);
        Assert.StartsWith("L0000  Context skip 16 size 0 [InstanceVariable p, VirtualFunction 'ClientMessage'", raw[0], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(113, fn.Script[1].NativeIndex);
    }

    /// <summary>HP1.md §3: 6 gestures in HPBase.u (point arrays).</summary>
    [SkippableFact]
    public void HP1_gestures()
    {
        var reg = HP1Registry();
        var gestures = Gesture.LoadAll(reg);
        Assert.Equal(new[] { "HPBase.AlohoPattern", "HPBase.FlipPattern", "HPBase.LevPattern", "HPBase.AvifPattern",
            "HPBase.IncendioPattern", "HPBase.LumosPattern" }, gestures.Select(g => g.Path));
        Assert.Equal(new[] { 32, 20, 15, 28, 30, 26 }, gestures.Select(g => g.Points.Count));
        Assert.All(gestures, g => Assert.Equal(32, g.Segments.Count));
        var p0 = gestures[0].Points[0];
        Assert.Equal(0.48495f, p0.X, 5);
        Assert.Equal(0f, p0.Y);
        Assert.Equal((0f, 1f, 0f), gestures[0].Points[13]);
        // Normalised to the unit square (one AvifPattern point is at X=1.0067).
        Assert.All(gestures.SelectMany(g => g.Points), p => { Assert.InRange(p.X, -0.01f, 1.01f); Assert.InRange(p.Y, -0.01f, 1.01f); Assert.Equal(0f, p.Z); });
    }

    /// <summary>The typed decoder also serves placed actors: Lev_Tut1.harry0 (HP1.md §3, state-frame example).</summary>
    [SkippableFact]
    public void HP1_placed_actor_decodes_against_its_class()
    {
        var reg = HP1Registry();
        var map = TestData.RequireHP1().Packages.Get("Lev_Tut1");
        var harry0 = map.FindExport("harry0");
        Assert.NotNull(harry0);
        var props = reg.DecodeObject(map, harry0);
        Assert.Equal("Harry", props.Class.Name);
        Assert.Equal(0, props.ErrorCount);
        var loc = props["Location"] as StructValue;
        Assert.NotNull(loc);
        Assert.Equal(new[] { "X", "Y", "Z" }, loc.Fields.Select(f => f.Key));
        Assert.Contains(props.Items, p => p.Declaration != null && p.Declaration.OwnerName == "Actor");
    }

    /// <summary>HP2.md §4: the v79 walker parses 27,039 / 27,039 fields of the 11 script packages.</summary>
    [SkippableFact]
    public void HP2_v79_walk_parses_every_field()
    {
        var game = TestData.RequireHP2();
        var pkgs = ClassRegistry.SystemScriptPackages(game);
        Assert.Same(TokenTable.KnowWonderV79, TokenTable.ForVersion(game.Packages.Get("Engine").Version));
        var (ok, fails) = WalkAll(game, null, pkgs);
        Assert.Empty(fails);
        Assert.Equal(27039, ok.Values.Sum());
    }
}
