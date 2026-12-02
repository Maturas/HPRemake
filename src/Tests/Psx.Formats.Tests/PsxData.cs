using Psx.Formats.Disc;
using Psx.Formats.Strat;

namespace Psx.Formats.Tests;

/// <summary>
/// Locates the owner's PS1 disc images (HP1_PS1 / HP2_PS1 next to src\, found by walking up from the test binary,
/// so a git worktree under .claude\worktrees finds the main checkout's data) and the Python tools' outputs
/// (work\hp1_ps1, work\hp2_ps1). Data is opened read-only.
/// </summary>
public static class PsxData
{
    static readonly Dictionary<PsxGame, (PsxDisc, PotterArchive)> _open = new();

    public static string FindUp(string name)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var p = Path.Combine(d.FullName, name);
            if (Directory.Exists(p)) return p;
            d = d.Parent;
        }
        return null;
    }

    public static string DiscFolder(PsxGame g) => FindUp(g == PsxGame.HP1 ? "HP1_PS1" : "HP2_PS1");

    /// <summary>Python tool outputs (census.tsv, asl_usage.tsv ...), or null.</summary>
    public static string Work(PsxGame g)
    {
        // the first work\hpN_ps1 found walking up (a worktree may have its own work\ without the tool outputs)
        var sub = Path.Combine("work", g == PsxGame.HP1 ? "hp1_ps1" : "hp2_ps1");
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var p = Path.Combine(d.FullName, sub);
            if (Directory.Exists(p)) return p;
            d = d.Parent;
        }
        return null;
    }

    public static (PsxDisc disc, PotterArchive dat) Require(PsxGame g)
    {
        var dir = DiscFolder(g);
        Skip.If(dir == null || Directory.GetFiles(dir, "*.bin").Length == 0, g + " PS1 disc image not present");
        lock (_open)
        {
            if (!_open.TryGetValue(g, out var v))
            {
                var disc = new PsxDisc(Directory.GetFiles(dir, "*.bin")[0]);
                v = (disc, new PotterArchive(disc));
                _open[g] = v;
            }
            return v;
        }
    }

    public static string RequireWork(PsxGame g, string file)
    {
        var w = Work(g);
        var p = w == null ? null : Path.Combine(w, file);
        Skip.If(p == null || !File.Exists(p), "work\\" + g + "_ps1\\" + file + " (Python tool output) not present");
        return p;
    }

    public static List<Dictionary<string, string>> Tsv(string path)
    {
        var lines = File.ReadAllLines(path);
        var head = lines[0].Split('\t');
        var o = new List<Dictionary<string, string>>();
        foreach (var l in lines.Skip(1))
        {
            if (l.Length == 0) continue;
            var c = l.Split('\t');
            var row = new Dictionary<string, string>();
            for (int i = 0; i < head.Length; i++) row[head[i]] = i < c.Length ? c[i] : "";
            o.Add(row);
        }
        return o;
    }
}
