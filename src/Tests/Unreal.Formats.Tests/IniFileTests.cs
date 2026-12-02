using System.Text;
using Unreal.Formats.Core;

namespace Unreal.Formats.Tests;

public class IniFileTests
{
    static IniFile Parse(string text) => new IniFile("test.int", Encoding.Latin1.GetBytes(text));

    /// <summary>
    /// The engine's config reader keeps everything after '=' up to the line end: dialog subtitles in hpdialog.int/.eng
    /// end in spaces (e.g. "FLITWICK_019=Congratulations, Mr. Potter.  You completed the Challenge!  "), and the HUD
    /// lays out the text with them.
    /// </summary>
    [Fact]
    public void Values_keep_leading_and_trailing_spaces()
    {
        var ini = Parse("[All]\r\nline_1=Peeves! You'll be banished for this! \r\n  line_2 =  two leading, three trailing   \r\nplain=x\r\n");
        Assert.Equal("Peeves! You'll be banished for this! ", ini.Get("All", "line_1"));
        Assert.Equal("  two leading, three trailing   ", ini.Get("All", "LINE_2"));
        Assert.Equal("x", ini.Get("All", "plain"));
        Assert.Equal("Peeves! You'll be banished for this! ", ini.SectionOrdered("All")[0].Value);
    }

    [Fact]
    public void Sections_comments_and_blank_lines_still_parse_with_padding()
    {
        var ini = Parse("; comment = no\n  [Engine.Engine]  \nGameEngine=Engine.GameEngine\n\n   \nnovalue\n=nokey\nempty=\n");
        Assert.Equal("Engine.GameEngine", ini.Get("Engine.Engine", "GameEngine"));
        Assert.Equal("", ini.Get("Engine.Engine", "empty"));
        Assert.Null(ini.Get("", "; comment"));
        Assert.Equal(2, ini.SectionOrdered("Engine.Engine").Count);
    }

    /// <summary>Real data: the trailing spaces of hpdialog.int survive (91 lines end in a space).</summary>
    [SkippableFact]
    public void HP1_dialog_lines_keep_trailing_spaces()
    {
        string path = System.IO.Path.Combine(TestData.HP1Root, "System", "hpdialog.int");
        Skip.IfNot(System.IO.File.Exists(path), "hpdialog.int not present");
        var ini = new IniFile(path);
        int trailing = 0;
        foreach (var s in ini.Sections)
            foreach (var kv in ini.SectionOrdered(s))
                if (kv.Value.EndsWith(' ')) trailing++;
        Assert.True(trailing >= 80, $"{trailing} values end in a space");
    }
}
