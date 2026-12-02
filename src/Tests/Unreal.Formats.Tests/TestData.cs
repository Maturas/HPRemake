using Unreal.Formats.Core;

namespace Unreal.Formats.Tests;

/// <summary>
/// Locates the original game data for golden tests. Tests call <see cref="RequireHP1"/> (or HP2/HP3),
/// which skips the test when the data folder is absent (e.g. on CI without game files).
/// </summary>
public static class TestData
{
    public static readonly string RepoRoot = FindRepoRoot();

    public static string HP1Root => Path.Combine(RepoRoot, "HP1");
    public static string HP2Root => Path.Combine(RepoRoot, "work", "hp2", "install");
    public static string HP3Root => Path.Combine(RepoRoot, "HP3");
    /// <summary>Outputs of the Python reference tools (docs/analysis), used as test oracles.</summary>
    public static string Work(string sub) => Path.Combine(RepoRoot, "work", sub);

    static readonly Lazy<GameData> _hp1 = new(() => new GameData(GameId.HP1, HP1Root));
    static readonly Lazy<GameData> _hp2 = new(() => new GameData(GameId.HP2, HP2Root));
    static readonly Lazy<GameData> _hp3 = new(() => new GameData(GameId.HP3, HP3Root));

    public static GameData RequireHP1()
    {
        Skip.IfNot(Directory.Exists(Path.Combine(HP1Root, "System")), "HP1 data not present");
        return _hp1.Value;
    }

    public static GameData RequireHP2()
    {
        Skip.IfNot(Directory.Exists(HP2Root), "HP2 install (work\\hp2\\install) not present");
        return _hp2.Value;
    }

    public static GameData RequireHP3()
    {
        Skip.IfNot(Directory.Exists(Path.Combine(HP3Root, "system")), "HP3 data not present");
        return _hp3.Value;
    }

    static string FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "src", "HPRemake.sln"))) d = d.Parent;
        return d?.FullName ?? Directory.GetCurrentDirectory();
    }
}
