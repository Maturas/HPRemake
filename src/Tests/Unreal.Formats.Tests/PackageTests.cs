using Unreal.Formats.Core;

namespace Unreal.Formats.Tests;

public class PackageTests
{
    /// <summary>docs/analysis/HP1.md §1: 245 packages, all licensee 0, versions v61..v76.</summary>
    [SkippableFact]
    public void HP1_all_packages_open()
    {
        var game = TestData.RequireHP1();
        var files = game.Packages.AllPackageFiles.ToList();
        Assert.Equal(245, files.Count);
        foreach (var f in files)
        {
            var p = Package.Load(f);
            Assert.Equal(0, p.Licensee);
            Assert.InRange(p.Version, 61, 76);
            Assert.All(p.Exports, e => Assert.True(e.SerialSize == 0 || e.SerialOffset + e.SerialSize <= p.Data.Length));
        }
    }

    [SkippableFact]
    public void HP1_HarryPotter_u_tables_match_reference()
    {
        var game = TestData.RequireHP1();
        var p = game.Packages.Get("HarryPotter");
        Assert.NotNull(p);
        Assert.Equal(76, p.Version);
        Assert.Equal(2875, p.Names.Count);
        Assert.Equal(521, p.Imports.Count);
        Assert.Equal(1869, p.Exports.Count);
    }

    [SkippableFact]
    public void HP1_imports_resolve_across_packages()
    {
        var game = TestData.RequireHP1();
        var p = game.Packages.Get("HarryPotter");
        // Harry's superclass chain goes through HPBase.baseHarry (an import).
        var harry = p.FindExport("Harry", "Class");
        Assert.NotNull(harry);
        Assert.True(harry.SuperRef < 0);
        Assert.True(game.Packages.Resolve(p, harry.SuperRef, out var defPkg, out var super));
        Assert.Equal("HPBase", defPkg.Name);
        Assert.Equal("baseHarry", super.Name);
    }

    [SkippableFact]
    public void HP1_placed_harry_has_state_frame_and_location()
    {
        var game = TestData.RequireHP1();
        var map = game.Packages.Get("Lev_Tut1");
        var harry = map.Exports.First(e => e.ClassName == "Harry");
        Assert.True(harry.HasStack);
        var props = ObjectReader.ReadObject(map, harry, out _);
        Assert.True(props.TryGetVector("Location", out _, out _, out _));
    }

    [SkippableFact]
    public void HP1_localised_dialog_package_is_selected()
    {
        var game = TestData.RequireHP1();
        Assert.EndsWith("AllDialog.eng_uax", game.Packages.FileOf("AllDialog"), StringComparison.OrdinalIgnoreCase);
    }
}
