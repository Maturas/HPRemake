using HP.Convert;
using Unreal.Formats.Audio;
using Xunit.Abstractions;

namespace Unreal.Formats.Tests;

/// <summary>H2.1: HP2's streamed Ogg Vorbis music through IOggDecoder (NVorbis 0.10.5, owner decision HD3).</summary>
public class OggTests
{
    readonly ITestOutputHelper _o;
    public OggTests(ITestOutputHelper o) { _o = o; }

    [Fact]
    public void SniffingAndPcmConversion()
    {
        Assert.True(OggVorbis.IsOgg(new byte[] { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 0 }));
        Assert.False(OggVorbis.IsOgg(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' }));
        Assert.Throws<Unreal.Formats.Core.UFormatException>(() => OggVorbis.Decode(new byte[] { 1, 2, 3, 4 }));
        Assert.Equal((short)32767, OggVorbis.ToPcm16(1.5f));
        Assert.Equal((short)-32768, OggVorbis.ToPcm16(-1.5f));
        Assert.Equal((short)0, OggVorbis.ToPcm16(0f));
        Assert.Equal((short)16384, OggVorbis.ToPcm16(0.5f)); // 16383.5 rounds away from zero
    }

    /// <summary>A short HP2 Ogg decodes with the stream's rate/channels and about its last granule position of frames.</summary>
    [SkippableFact]
    public void Hp2MusicDecodes()
    {
        TestData.RequireHP2();
        string f = Path.Combine(TestData.HP2Root, "Music", "sm_wwa_willowLevel3hitp_01.ogg");
        Skip.IfNot(File.Exists(f), "HP2 Music not present");
        var data = File.ReadAllBytes(f);
        var pcm = new NVorbisOggDecoder().Decode(new MemoryStream(data));
        long granule = LastGranule(data);
        _o.WriteLine($"{pcm.SampleRate} Hz, {pcm.Channels} ch, {pcm.Frames} frames, last granule {granule}");
        Assert.True(pcm.SampleRate == 22050 || pcm.SampleRate == 44100);
        Assert.InRange(pcm.Channels, 1, 2);
        Assert.InRange(pcm.Frames, granule - 4096, granule);
        Assert.Contains(pcm.Samples, s => s != 0);
    }

    /// <summary>The 3 HP2 files whose last page continues a packet and ends the stream (NVorbis 0.10.5 hangs on them
    /// as they are): NVorbisOggDecoder works round it and cuts to the last granule.</summary>
    [SkippableTheory]
    [InlineData("sm_qud_draco.ogg")]
    [InlineData("sm_qud_dracor.ogg")]
    [InlineData("sm_ctr_GhostChamber_LP.ogg")]
    public void Hp2FilesEndingInAContinuedPageDecode(string name)
    {
        TestData.RequireHP2();
        string f = Path.Combine(TestData.HP2Root, "Music", name);
        Skip.IfNot(File.Exists(f), "HP2 Music not present");
        var data = File.ReadAllBytes(f);
        var task = Task.Run(() => new NVorbisOggDecoder().Decode(new MemoryStream(data)));
        Assert.True(task.Wait(TimeSpan.FromSeconds(60)), "decoder did not return");
        var pcm = task.Result;
        long granule = LastGranule(data);
        _o.WriteLine($"{name}: {pcm.Frames} frames, last granule {granule}");
        Assert.InRange(pcm.Frames, granule - 4096, granule);
    }

    /// <summary>The absolute granule position of the last Ogg page (bytes 6..13 of the last "OggS" header).</summary>
    static long LastGranule(byte[] d)
    {
        for (int i = d.Length - 27; i >= 0; i--)
            if (d[i] == 'O' && d[i + 1] == 'g' && d[i + 2] == 'g' && d[i + 3] == 'S') return BitConverter.ToInt64(d, i + 6);
        return -1;
    }
}
