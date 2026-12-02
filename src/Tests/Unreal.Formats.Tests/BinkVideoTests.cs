using Unreal.Formats.Audio;
using Unreal.Formats.Textures;
using Unreal.Formats.Video;
using Xunit.Abstractions;

namespace Unreal.Formats.Tests;

/// <summary>
/// H3.7 T4: the own Bink 1 video decoder (Video/BinkVideo.cs) on HP3's movies — the tables against the game's
/// binkw32.dll bytes, exact bit consumption of every frame of every movie (each frame's planes end on the packet end),
/// and pictures (written as PNG for inspection; no video is shown or played).
/// </summary>
public class BinkVideoTests
{
    readonly ITestOutputHelper _o;
    public BinkVideoTests(ITestOutputHelper o) { _o = o; }

    static string MoviesDir => Path.Combine(TestData.HP3Root, "Movies");

    [SkippableFact]
    public void Tables_match_the_games_binkw32()
    {
        TestData.RequireHP3();
        var dll = File.ReadAllBytes(Path.Combine(TestData.HP3Root, "system", "binkw32.dll"));
        int Off(uint va)
        {
            int pe = BitConverter.ToInt32(dll, 0x3c);
            int nsec = BitConverter.ToUInt16(dll, pe + 6), opt = BitConverter.ToUInt16(dll, pe + 20);
            uint imageBase = BitConverter.ToUInt32(dll, pe + 24 + 28);
            int o = pe + 24 + opt;
            for (int i = 0; i < nsec; i++, o += 40)
            {
                uint vsz = BitConverter.ToUInt32(dll, o + 8), vaddr = BitConverter.ToUInt32(dll, o + 12), rsz = BitConverter.ToUInt32(dll, o + 16), raw = BitConverter.ToUInt32(dll, o + 20);
                uint rva = va - imageBase;
                if (rva >= vaddr && rva < vaddr + Math.Max(vsz, rsz)) return (int)(raw + rva - vaddr);
            }
            throw new InvalidOperationException("address not mapped");
        }
        Assert.Equal(dll.Skip(Off(BinkVideoTables.TreeLensVa)).Take(256), BinkVideoTables.TreeLens);
        Assert.Equal(dll.Skip(Off(BinkVideoTables.TreeBitsVa)).Take(256), BinkVideoTables.TreeBits);
        Assert.Equal(dll.Skip(Off(BinkVideoTables.ScanVa)).Take(64), BinkVideoTables.Scan);
        Assert.Equal(dll.Skip(Off(BinkVideoTables.PatternsVa)).Take(1024), BinkVideoTables.Patterns);
        for (int i = 0; i < 1024; i++)
        {
            Assert.Equal(BitConverter.ToInt32(dll, Off(BinkVideoTables.IntraQuantVa) + 4 * i), BinkVideoTables.IntraQuant[i]);
            Assert.Equal(BitConverter.ToInt32(dll, Off(BinkVideoTables.InterQuantVa) + 4 * i), BinkVideoTables.InterQuant[i]);
        }
        // The scan is a permutation, every pattern too; every tree is a complete prefix code (Kraft sum 1).
        Assert.Equal(Enumerable.Range(0, 64), BinkVideoTables.Scan.Select(b => (int)b).OrderBy(x => x));
        for (int p = 0; p < 16; p++) Assert.Equal(Enumerable.Range(0, 64), BinkVideoTables.Patterns.Skip(p * 64).Take(64).Select(b => (int)b).OrderBy(x => x));
        for (int t = 0; t < 16; t++) Assert.Equal(1.0, BinkVideoTables.TreeLens.Skip(t * 16).Take(16).Sum(l => Math.Pow(2, -l)), 9);
    }

    /// <summary>Every frame of every HP3 movie decodes and ends exactly on its packet (after the 32-bit plane alignment).</summary>
    [SkippableFact]
    public void All_hp3_movies_decode_exactly_to_their_packets()
    {
        TestData.RequireHP3();
        int movies = 0, frames = 0, exact = 0;
        var fails = new List<string>();
        foreach (var f in Directory.GetFiles(MoviesDir, "*.bik").OrderBy(x => x))
        {
            var bytes = File.ReadAllBytes(f);
            var bf = BinkFile.Parse(bytes, 0, bytes.Length);
            var dec = new BinkVideoDecoder(bf);
            int ok = 0, firstBad = -1;
            string err = null;
            for (int i = 0; i < bf.Frames; i++)
            {
                try { dec.DecodeFrame(i); }
                catch (Exception ex) { err = ex.Message; firstBad = i; break; }
                frames++;
                if (dec.LastPlaneSlack == 0) { ok++; exact++; }
                string png = Environment.GetEnvironmentVariable("BINK_PNG_OUT");
                if (png != null && i == bf.Frames / 2)
                {
                    var rgba = new byte[bf.Width * bf.Height * 4];
                    dec.ToRgba(rgba);
                    PngWriter.WriteRgba(Path.Combine(png, Path.GetFileNameWithoutExtension(f) + "_mid.png"), bf.Width, bf.Height, rgba);
                }
                else if (firstBad < 0) firstBad = i;
            }
            movies++;
            _o.WriteLine($"{Path.GetFileName(f)} rev {bf.Revision} {bf.Width}x{bf.Height} flags 0x{bf.VideoFlags:x} tracks {bf.Tracks.Length}: {ok}/{bf.Frames} exact{(firstBad >= 0 ? $", first off at {firstBad}" : "")}{(err != null ? " — " + err : "")}");
            if (ok != bf.Frames) fails.Add(Path.GetFileName(f));
        }
        _o.WriteLine($"{movies} movies, {frames} frames decoded, {exact} exact");
        Assert.True(fails.Count == 0, "not exact: " + string.Join(", ", fails));
    }

    /// <summary>The newspaper photo (SiriusPhoto.bik, 128×128 grey, 200 frames): pictures with content that changes.</summary>
    [SkippableFact]
    public void Sirius_photo_decodes_to_a_moving_picture()
    {
        TestData.RequireHP3();
        var bytes = File.ReadAllBytes(Path.Combine(MoviesDir, "SiriusPhoto.bik"));
        var bf = BinkFile.Parse(bytes, 0, bytes.Length);
        Assert.Equal(128, bf.Width);
        Assert.True((bf.VideoFlags & BinkVideoDecoder.FlagGray) != 0);
        var dec = new BinkVideoDecoder(bf);
        var rgba = new byte[128 * 128 * 4];
        string outDir = Environment.GetEnvironmentVariable("BINK_PNG_OUT");
        byte[] prev = null;
        int changed = 0;
        double minStd = double.MaxValue;
        for (int i = 0; i < bf.Frames; i++)
        {
            dec.DecodeFrame(i);
            Assert.Equal(0, dec.LastPlaneSlack);
            dec.ToRgba(rgba);
            double mean = 0, sq = 0;
            for (int k = 0; k < 128 * 128; k++) { mean += rgba[k * 4]; sq += rgba[k * 4] * (double)rgba[k * 4]; }
            mean /= 128 * 128; double std = Math.Sqrt(sq / (128 * 128) - mean * mean);
            minStd = Math.Min(minStd, std);
            if (prev != null && !prev.AsSpan().SequenceEqual(rgba)) changed++;
            prev = (byte[])rgba.Clone();
            if (outDir != null && (i % 40 == 0 || i == bf.Frames - 1)) PngWriter.WriteRgba(Path.Combine(outDir, $"sirius_{i:000}.png"), 128, 128, rgba);
            if (i % 40 == 0) _o.WriteLine($"frame {i}: mean {mean:0.0} std {std:0.0}");
        }
        _o.WriteLine($"{changed} of {bf.Frames - 1} frames differ from the one before; min std {minStd:0.0}");
        Assert.True(minStd > 10, "every frame is a picture, not flat");
        Assert.True(changed > bf.Frames / 2, "the picture moves");
    }
}
