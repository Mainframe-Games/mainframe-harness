using MainframeHarness.Core.Terminal;

namespace MainframeHarness.Core.Tests.Terminal;

public sealed class TerminalScreenTests
{
    private static string Line(TerminalScreen s, int y) => TerminalScreen.Text(s.Lines[y]);

    [Fact]
    public void PrintsWrapsAndScrollsIntoScrollback()
    {
        var s = new TerminalScreen(4, 2);
        s.Feed("abcdef\r\nxy");
        Assert.Equal("abcd", TerminalScreen.Text(s.Scrollback[0]));
        Assert.Equal("ef", Line(s, 0));
        Assert.Equal("xy", Line(s, 1));
        Assert.Equal((2, 1), (s.CursorX, s.CursorY));
    }

    [Fact]
    public void CursorMovementAndErase()
    {
        var s = new TerminalScreen(10, 3);
        s.Feed("abcdef\u001b[1;3H\u001b[K\u001b[2;2HZ\u001b[3;1Hq\u001b[2J");
        Assert.Equal("", Line(s, 0));
        s.Feed("\u001b[Habcdef\u001b[1;3H\u001b[K");
        Assert.Equal("ab", Line(s, 0));
        s.Feed("\u001b[1;1H\u001b[2P");
        Assert.Equal("", Line(s, 0));
    }

    [Fact]
    public void Colours16_256AndTrueColour()
    {
        var s = new TerminalScreen(10, 1);
        s.Feed("\u001b[1;31mR\u001b[38;5;200mX\u001b[38;2;1;2;3mY\u001b[48:2::9:8:7mZ\u001b[0mW");
        var l = s.Lines[0];
        Assert.Equal(1, l[0].Fg);
        Assert.True(l[0].Attr.HasFlag(CellAttr.Bold));
        Assert.Equal(200, l[1].Fg);
        Assert.Equal(TerminalScreen.Rgb | 0x010203, l[2].Fg);
        Assert.Equal(TerminalScreen.Rgb | 0x090807, l[3].Bg);
        Assert.Equal((-1, -1, CellAttr.None), (l[4].Fg, l[4].Bg, l[4].Attr));
    }

    [Fact]
    public void AlternateScreenRestoresTheMainOne()
    {
        var s = new TerminalScreen(10, 2);
        s.Feed("main\u001b[?1049h\u001b[Halt");
        Assert.True(s.AltScreen);
        Assert.Equal("alt", Line(s, 0));
        s.Feed("\u001b[?1049l");
        Assert.Equal("main", Line(s, 0));
        Assert.Equal(4, s.CursorX);
    }

    [Fact]
    public void ScrollRegionInsertDeleteLinesAndReplies()
    {
        var s = new TerminalScreen(5, 4);
        s.Feed("1\r\n2\r\n3\r\n4\u001b[2;3r\u001b[2;1H\u001b[L");
        Assert.Equal(["1", "", "2", "4"], Enumerable.Range(0, 4).Select(y => Line(s, y)));
        s.Feed("\u001b[r\u001b[3;2H\u001b[6n\u001b]0;my title\u0007\u001b[?2004h\u001b[?1h");
        Assert.Equal("\u001b[3;2R", s.TakeResponses());
        Assert.Equal("my title", s.Title);
        Assert.True(s.BracketedPaste);
        Assert.True(s.AppCursorKeys);
    }

    [Fact]
    public void ResizeKeepsTheCursorLine()
    {
        var s = new TerminalScreen(6, 4);
        s.Feed("a\r\nb\r\nc\r\nd");
        s.Resize(3, 2);
        Assert.Equal("c", Line(s, 0));
        Assert.Equal("d", Line(s, 1));
        Assert.Equal(1, s.CursorY);
        Assert.Equal(["a", "b"], s.Scrollback.Select(TerminalScreen.Text));
    }

    [Fact]
    public void WideCharactersTakeTwoCellsAndUtf8SplitsAcrossChunks()
    {
        var s = new TerminalScreen(6, 1);
        var bytes = System.Text.Encoding.UTF8.GetBytes("日❯");
        s.Feed(bytes.AsSpan(0, 2));
        s.Feed(bytes.AsSpan(2));
        Assert.Equal(-1, s.Lines[0][1].Rune);
        Assert.Equal('❯', s.Lines[0][2].Rune);
        Assert.Equal(3, s.CursorX);
    }
}

public sealed class FontMetricsTests
{
    [Fact]
    public void ReadsTheMonospaceAdvance()
    {
        // head (unitsPerEm 2048 at +18) and hhea (advanceWidthMax 1233 at +10), each 64 bytes after a 2-table directory.
        var font = new byte[12 + 32 + 128];
        "\0\u0001\0\0"u8.CopyTo(font);
        font[5] = 2;
        void Table(int i, string tag, int at)
        {
            System.Text.Encoding.ASCII.GetBytes(tag).CopyTo(font, 12 + 16 * i);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(12 + 16 * i + 8), (uint)at);
        }

        Table(0, "head", 44);
        Table(1, "hhea", 108);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(44 + 18), 2048);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(108 + 10), 1233);
        Assert.Equal(1233f / 2048f, MainframeHarness.Core.Terminal.FontMetrics.MonoAdvanceEm(font));
        Assert.Null(MainframeHarness.Core.Terminal.FontMetrics.MonoAdvanceEm(new byte[8]));
    }
}
