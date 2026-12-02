using System.Globalization;
using Psx.Formats.Audio;
using Psx.Formats.Strat;
using Psx.Formats.Text;
using Psx.Formats.Wad;

namespace Psx.Formats.Tests;

public class DiscTests
{
    [SkippableTheory]
    [InlineData(PsxGame.HP1, "/EURO1.GAM", 52, 432128)]
    [InlineData(PsxGame.HP1, "/POTTER.DAT", 263, 503513088)]
    [InlineData(PsxGame.HP1, "/POTTER.DIR", 246119, 4044)]
    [InlineData(PsxGame.HP2, "/EURO1.GAM", 1059, 452608)]
    [InlineData(PsxGame.HP2, "/POTTER.DAT", 1284, 578578432)]
    [InlineData(PsxGame.HP2, "/POTTER.DIR", 1280, 7144)]
    public void Iso9660TreeMatchesAnalysis(PsxGame g, string path, int lba, int size)
    {
        var (disc, _) = PsxData.Require(g);
        var e = disc.Find(path);
        Assert.NotNull(e);
        Assert.Equal(lba, e.Lba);
        Assert.Equal(size, e.Size);
        Assert.False(e.IsForm2);
    }

    [SkippableFact]
    public void Hp1MovieIsForm2AndTreeMatchesPythonTree()
    {
        var (disc, _) = PsxData.Require(PsxGame.HP1);
        Assert.True(disc.Find("/MOVIES/EA.STR").IsForm2);
        var tree = PsxData.Tsv(PsxData.RequireWork(PsxGame.HP1, "tree.tsv"));
        foreach (var row in tree)
        {
            var e = disc.Find(row["path"]);
            Assert.NotNull(e);
            Assert.Equal(int.Parse(row["lba"]), e.Lba);
            Assert.Equal(int.Parse(row["size"]), e.Size);
            Assert.Equal(row["kind"] == "xa", e.IsForm2);
        }
    }

    [SkippableTheory]
    [InlineData(PsxGame.HP1, 202, 59)]
    [InlineData(PsxGame.HP2, 357, 78)]
    public void ArchiveDirectory(PsxGame g, int files, int levelWads)
    {
        var (_, dat) = PsxData.Require(g);
        Assert.Equal(files, dat.Entries.Count);
        Assert.Equal(levelWads, dat.LevelWads().Count);
        Assert.All(dat.Entries, e => Assert.Equal(0, e.Offset % 2048));
        // the executable on disc is a PS-X EXE
        var (disc, _) = PsxData.Require(g);
        var exe = disc.ReadFile(disc.Find("/EURO1.GAM"));
        Assert.Equal("PS-X EXE", System.Text.Encoding.ASCII.GetString(exe, 0, 8));
        // duplicate directory entries (HP2 only) hold byte-identical copies
        foreach (var grp in dat.Entries.GroupBy(e => e.Name).Where(x => x.Count() > 1))
        {
            Assert.Equal(PsxGame.HP2, g);
            var copies = grp.Select(e => dat.Read(e)).ToList();
            Assert.All(copies, c => Assert.True(c.AsSpan().SequenceEqual(copies[0])));
        }
    }
}

/// <summary>Every level WAD of both games against the Python census (work\hpN_ps1\census.tsv, written by batch.py).</summary>
public class WadCensusTests
{
    static int I(string s) => string.IsNullOrEmpty(s) ? 0 : int.Parse(s, CultureInfo.InvariantCulture);

    [SkippableTheory]
    [InlineData(PsxGame.HP1, "T1L1M001.WAD", 39, 62400, 1024, 72832)] // 0°
    [InlineData(PsxGame.HP1, "T1L1M001.WAD", 37, 56448, 1024, 72768)] // 90°
    [InlineData(PsxGame.HP1, "T1L1M001.WAD", 0, 384, 4736, 2688)] // 180°
    [InlineData(PsxGame.HP1, "T1L1M001.WAD", 43, 66752, 4096, 77184)] // 270°
    [InlineData(PsxGame.HP2, "T1L4M001.WAD", 11, 72704, 3904, 25984)]
    public void WorldMeshAppliesChunkYawToItsFirstFace(PsxGame game, string name, int chunk, int x, int y, int z)
    {
        var (_, archive) = PsxData.Require(game);
        var wad = new WadFile(name, archive.Read(name));
        int model = Bin.S32(wad.Level.D, wad.Level.Map.ChunkModel + chunk * 4);
        var mesh = PsxMesh.BuildWorld(wad.Level, wad.Textures, i => i == chunk ? model : -1);
        Assert.Equal((x, y, z), mesh.Positions[0]);
    }

    [SkippableTheory]
    [InlineData(PsxGame.HP1)]
    [InlineData(PsxGame.HP2)]
    public void AllWadsMatchPythonCensus(PsxGame g)
    {
        var (_, dat) = PsxData.Require(g);
        var census = PsxData.Tsv(PsxData.RequireWork(g, "census.tsv"));
        Assert.Equal(dat.LevelWads().Count, census.Count);
        var mismatches = new List<string>();
        void Eq(string wad, string field, int want, int got) { if (want != got) mismatches.Add($"{wad}.{field}: python {want}, C# {got}"); }
        foreach (var row in census)
        {
            string name = row["file"];
            var w = new WadFile(name, dat.Read(name));
            var t = w.Textures;
            Assert.True(row["name"] == t.Name, name + ": name " + t.Name);
            if (row["level_id"] != "None") Eq(name, "level_id", I(row["level_id"]), t.LevelId ?? -1);
            Eq(name, "textures", I(row["textures"]), t.TextureCount);
            Eq(name, "pages", I(row["pages"]), t.PageCount);
            var s = w.Sounds;
            Eq(name, "samples", I(row["samples"]), s.A.Count + s.B.Count);
            Eq(name, "bank_samples", I(row["bank_samples"]), s.Banks.Sum(b => b.Records.Count));
            Eq(name, "streams", I(row["streams"]), s.Streams.Count);
            var x = w.Level;
            Eq(name, "models", I(row["models"]), x.Models.Count);
            Eq(name, "anims", I(row["anims"]), x.Anims.Count);
            Eq(name, "strats", I(row["strats"]), x.Strats.Count);
            Eq(name, "wmodels", I(row["wmodels"]), x.WorldModels.Count);
            Eq(name, "chunks", I(row["chunks"]), x.Map?.NChunks ?? 0);
            Eq(name, "actors", I(row["actors"]), x.ActorCount);
            Eq(name, "lights", I(row["lights"]), x.LightCount);
            Eq(name, "xspd_ok", 1, x.WalkedToEnd ? 1 : 0);
            if (row["world_faces"] != "") Eq(name, "world_faces", I(row["world_faces"]), PsxMesh.BuildWorld(x, t).FaceCount);
        }
        Assert.True(mismatches.Count == 0, string.Join("\n", mismatches.Take(40)));
    }

    [SkippableFact]
    public void Hp1CastleHubAtlasMatchesPython()
    {
        var (_, dat) = PsxData.Require(PsxGame.HP1);
        var tsv = PsxData.Tsv(PsxData.RequireWork(PsxGame.HP1, Path.Combine("wad", "T1L1M001", "atlas.tsv")));
        var t = new WadFile("T1L1M001.WAD", dat.Read("T1L1M001.WAD")).Textures;
        var atlas = new TextureAtlas(t);
        Assert.Equal(tsv.Count, t.TextureCount);
        for (int i = 0; i < tsv.Count; i++)
        {
            var r = tsv[i];
            Assert.Equal((I(r["x"]), I(r["y"]), I(r["w"]), I(r["h"])), atlas.Rects[i]);
            if (t.Records[i].Width == I(r["w"]) && t.Records[i].Height == I(r["h"]))
            {
                Assert.Equal(I(r["depth"]), t.Records[i].Bpp);
                Assert.Equal(I(r["abr"]), t.Records[i].Abr);
            }
        }
    }

    [SkippableFact]
    public void Hp1CastleHubSamplesDecodeAndStreamsResolve()
    {
        var (_, dat) = PsxData.Require(PsxGame.HP1);
        var w = new WadFile("T1L1M001.WAD", dat.Read("T1L1M001.WAD"));
        var s = w.Sounds;
        int p = s.ADataOffset, total = 0;
        foreach (var r in s.A)
        {
            var pcm = SpuAdpcm.Decode(w.Data, p, (int)r.Size, out _);
            Assert.Equal((int)r.Size / 16 * 28, pcm.Length);
            p += (int)r.Size;
            total += (int)r.Size;
        }
        Assert.Equal(s.ADataSize, total);
        // 153 streams, 985.6 s in the analysis (sum of decoded sample counts / rate)
        Assert.Equal(153, s.Streams.Count);
        double secs = s.Streams.Sum(st => st.Size / 16 * 28 / (double)st.Rate);
        Assert.InRange(secs, 985.5, 985.7);
        Assert.All(s.Streams, st => Assert.True(w.StreamOffset + s.StreamBase + st.Offset + st.Size <= w.Data.Length));
    }

    [SkippableTheory]
    [InlineData(PsxGame.HP1, false, 2269)]
    [InlineData(PsxGame.HP2, true, 7239)]
    public void TextTables(PsxGame g, bool hp2, int levelTextIds)
    {
        var (_, dat) = PsxData.Require(g);
        var eng = PsxText.LanguageBin(dat.Read("ENGLISH.BIN"), hp2, out bool toEnd);
        Assert.True(toEnd);
        Assert.True(eng.Count > 100);
        int ids = 0;
        foreach (var name in dat.LevelWads())
        {
            var w = new WadFile(name, dat.Read(name));
            var c = w["XSPL"];
            if (c.Size <= 12) continue;
            ids += PsxText.Xspl(w.Data, c.Offset).Count;
        }
        Assert.Equal(levelTextIds, ids);
    }
}

/// <summary>Strat bytecode: the C# disassembler reproduces asl.py census exactly.</summary>
public class StratCensusTests
{
    [SkippableTheory]
    [InlineData(PsxGame.HP1, 1992, 665664, 2)]
    [InlineData(PsxGame.HP2, 2864, 1031256, 12)]
    public void DisassemblyCensusMatchesAnalysis(PsxGame g, int blocks, int instructions, int bad)
    {
        var (disc, dat) = PsxData.Require(g);
        var sg = StratGame.For(g);
        var handlers = sg.ReadHandlers(disc.ReadFile(disc.Find("/EURO1.GAM")));
        Assert.Equal(g == PsxGame.HP1 ? 521 : 531, handlers.Length);
        Assert.Equal(g == PsxGame.HP1 ? 0x36EC4u : 0x3C1B0u, sg.Interpreter);

        int nb = 0, ni = 0, nbad = 0;
        var use = new Dictionary<int, int>();
        foreach (var name in dat.LevelWads())
        {
            var w = new WadFile(name, dat.Read(name));
            var x = w.Level;
            var ent = x.ActorEntries();
            nb += x.Strats.Count;
            foreach (var (p, n) in x.Strats)
            {
                var e = ent.Where(v => p <= v && v < p + n * 4).Distinct().OrderBy(v => v).ToList();
                if (e.Count == 0) continue;
                foreach (var ins in StratDisassembler.Sweep(w.Data, p, p + n * 4, e, sg.OpCount).Values)
                {
                    ni++;
                    if (ins.Bad) nbad++;
                    use[ins.Op] = use.GetValueOrDefault(ins.Op) + 1;
                }
            }
        }
        Assert.Equal(blocks, nb);
        Assert.Equal(instructions, ni);
        Assert.Equal(bad, nbad);
        var usage = PsxData.Work(g) is string wk && File.Exists(Path.Combine(wk, "asl_usage.tsv")) ? PsxData.Tsv(Path.Combine(wk, "asl_usage.tsv")) : null;
        if (usage != null)
            foreach (var r in usage)
                Assert.Equal(int.Parse(r["count"]), use.GetValueOrDefault(Convert.ToInt32(r["op"], 16)));
    }

    [SkippableFact]
    public void Hp1PlayerStratNameAndText()
    {
        var (_, dat) = PsxData.Require(PsxGame.HP1);
        var w = new WadFile("T1L1M001.WAD", dat.Read("T1L1M001.WAD"));
        var (p, n) = w.Level.Strats[11];
        Assert.Equal(5727, n);
        Assert.Contains("HarryPotter", StratDisassembler.BlockStrings(w.Data, p, n));
        var ent = w.Level.ActorEntries().Where(v => p <= v && v < p + n * 4).Distinct().OrderBy(v => v);
        var seen = StratDisassembler.Sweep(w.Data, p, p + n * 4, ent, StratGame.HP1.OpCount, withText: true);
        Assert.Equal(4897, seen.Count);
        Assert.All(seen.Values, i => Assert.False(string.IsNullOrEmpty(i.Text)));
    }
}
