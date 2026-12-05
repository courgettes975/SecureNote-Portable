using SecureNote.Core.Markdown;
using Xunit;

namespace SecureNote.Tests;

public class RichMarkersTests
{
    private static IReadOnlyList<RichMarker> Markers(string text, int line = 0)
    {
        var doc = MarkdownParser.Parse(text);
        return RichMarkers.ForLine(doc.LineText(line), doc.Lines[line]);
    }

    [Fact]
    public void Heading_hides_the_hashes()
    {
        var m = Markers("## Titre");
        Assert.Equal(new RichMarker(0, 3, ""), Assert.Single(m));
    }

    [Fact]
    public void Bold_and_italic_markers_are_hidden()
    {
        var m = Markers("un **gras** et *italique*");
        Assert.Equal(4, m.Count);
        Assert.All(m, x => Assert.Equal("", x.Replacement));
        Assert.Equal(3, m[0].Start);
        Assert.Equal(2, m[0].Length);
    }

    [Fact]
    public void Bullet_becomes_a_glyph_and_keeps_indent()
    {
        var m = Markers("  - un point");
        Assert.Equal(new RichMarker(2, 2, "• "), Assert.Single(m));
    }

    [Fact]
    public void Tasks_show_checked_state()
    {
        Assert.Equal("☐ ", Markers("- [ ] a faire")[0].Replacement);
        Assert.Equal("☑ ", Markers("- [x] fait")[0].Replacement);
    }

    [Fact]
    public void Quote_becomes_a_bar()
    {
        Assert.Equal("▎ ", Markers("> citation")[0].Replacement);
    }

    [Fact]
    public void Tables_code_and_plain_numbered_lines_keep_their_source()
    {
        Assert.Empty(Markers("| a | b |\n|---|---|\n| **x** | y |", 2));
        Assert.Empty(Markers("```\ncode **x**\n```", 1));
        Assert.Empty(Markers("1. un"));
    }

    [Fact]
    public void Markers_never_overlap_and_stay_in_the_line()
    {
        string text = "> **a** ~~b~~ `c`";
        var m = Markers(text);
        int last = 0;
        foreach (var x in m) { Assert.True(x.Start >= last); Assert.True(x.End <= text.Length); last = x.End; }
    }
}

public class PortableRootLinuxTests
{
    [Theory]
    [InlineData("/opt/securenote-portable", true)]
    [InlineData("/usr/lib/securenote", true)]
    [InlineData("/media/usb/SecureNote", false)]
    [InlineData("/home/me/SecureNote", false)]
    public void System_install_folders_are_recognised(string path, bool expected) =>
        Assert.Equal(expected, SecureNote.Core.Portable.PortablePaths.IsSystemInstallFolder(path));
}
