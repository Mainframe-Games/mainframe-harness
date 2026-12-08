using System.Text;

namespace MainframeHarness.Core.Terminal;

[Flags]
public enum CellAttr : byte { None = 0, Bold = 1, Dim = 2, Italic = 4, Underline = 8, Inverse = 16 }

/// <summary>
/// One character cell. <see cref="Rune"/> 0 is blank, -1 the right half of a wide character. Colours: -1 is the
/// default, 0..255 the xterm palette, <see cref="TerminalScreen.Rgb"/> a 24-bit colour.
/// </summary>
public struct Cell
{
    public int Rune;
    public int Fg;
    public int Bg;
    public CellAttr Attr;

    public static readonly Cell Blank = new() { Rune = 0, Fg = -1, Bg = -1 };
}

/// <summary>
/// An xterm-compatible screen: feed it the shell's bytes, read the cells. Covers what shells, prompts (starship, p10k),
/// line editors, git, less and full-screen programs use: cursor movement, erase, insert/delete, scroll regions, SGR
/// (16, 256 and 24-bit colours), the alternate screen, DECSC/DECRC, application cursor keys, bracketed paste, device
/// status and attribute replies. Scrollback keeps the lines the main screen scrolls off.
/// </summary>
public sealed class TerminalScreen
{
    public const int Rgb = 0x1000000;
    private const int MaxScrollback = 5000;

    private enum State { Ground, Escape, Csi, Osc, OscEscape, IgnoreString, IgnoreStringEscape, Charset }

    private readonly Decoder _utf8 = Encoding.UTF8.GetDecoder();
    private readonly char[] _chars = new char[32768];
    private readonly List<int[]> _params = [];
    private readonly List<int> _group = [];
    private readonly StringBuilder _osc = new();
    private readonly StringBuilder _responses = new();
    private Cell[][] _main;
    private Cell[][] _alt;
    private State _state;
    private int _number = -1;
    private char _private;
    private int _highSurrogate;
    private Cell _pen = Cell.Blank;
    private (int X, int Y, Cell Pen) _saved;
    private (int X, int Y, Cell Pen) _savedMain;
    private bool _wrapPending;
    private bool _insertMode;
    private bool _autowrap = true;
    private int _top;
    private int _bottom;

    public TerminalScreen(int cols, int rows)
    {
        Cols = Math.Max(2, cols);
        Rows = Math.Max(1, rows);
        _main = NewLines(Rows, Cols);
        _alt = NewLines(Rows, Cols);
        _bottom = Rows - 1;
    }

    public int Cols { get; private set; }

    public int Rows { get; private set; }

    public int CursorX { get; private set; }

    public int CursorY { get; private set; }

    public bool CursorVisible { get; private set; } = true;

    public bool AltScreen { get; private set; }

    public bool AppCursorKeys { get; private set; }

    public bool BracketedPaste { get; private set; }

    public string? Title { get; private set; }

    /// <summary>Lines scrolled off the top of the main screen, oldest first.</summary>
    public List<Cell[]> Scrollback { get; } = [];

    /// <summary>Lines dropped from the front of <see cref="Scrollback"/> so far (renderers cache by absolute index).</summary>
    public long ScrollbackDropped { get; private set; }

    /// <summary>Bumped on every change.</summary>
    public int Version { get; private set; }

    /// <summary>The visible screen, top to bottom.</summary>
    public Cell[][] Lines => AltScreen ? _alt : _main;

    /// <summary>Replies the screen owes the program (cursor position, device attributes); empty when none.</summary>
    public string TakeResponses()
    {
        var r = _responses.ToString();
        _responses.Clear();
        return r;
    }

    public void Feed(ReadOnlySpan<byte> data)
    {
        while (data.Length > 0)
        {
            var take = Math.Min(data.Length, _chars.Length / 2);
            var n = _utf8.GetChars(data[..take], _chars, flush: false);
            for (var i = 0; i < n; i++) Feed(_chars[i]);
            data = data[take..];
        }

        Version++;
    }

    public void Feed(string text)
    {
        foreach (var c in text) Feed(c);
        Version++;
    }

    private void Feed(char c)
    {
        if (char.IsHighSurrogate(c)) { _highSurrogate = c; return; }
        var rune = c;
        if (char.IsLowSurrogate(c) && _highSurrogate != 0)
        {
            Process(char.ConvertToUtf32((char)_highSurrogate, c));
            _highSurrogate = 0;
            return;
        }

        _highSurrogate = 0;
        Process(rune);
    }

    private void Process(int c)
    {
        switch (_state)
        {
            case State.Ground:
                if (c == 0x1b) _state = State.Escape;
                else if (c < 0x20 || c == 0x7f) Control(c);
                else Print(c);
                break;
            case State.Escape:
                Escape(c);
                break;
            case State.Csi:
                Csi(c);
                break;
            case State.Osc:
                if (c == 7) { Osc(); _state = State.Ground; }
                else if (c == 0x1b) _state = State.OscEscape;
                else if (_osc.Length < 4096) _osc.Append(char.ConvertFromUtf32(c));
                break;
            case State.OscEscape:
                Osc();
                _state = State.Ground;
                if (c != '\\') Process(c);
                break;
            case State.IgnoreString:
                if (c == 7) _state = State.Ground;
                else if (c == 0x1b) _state = State.IgnoreStringEscape;
                break;
            case State.IgnoreStringEscape:
                _state = c == '\\' ? State.Ground : State.IgnoreString;
                break;
            case State.Charset:
                _state = State.Ground;
                break;
        }
    }

    private void Control(int c)
    {
        switch (c)
        {
            case 8: // BS
                if (CursorX > 0) CursorX--;
                _wrapPending = false;
                break;
            case 9: // HT
                CursorX = Math.Min(Cols - 1, (CursorX / 8 + 1) * 8);
                _wrapPending = false;
                break;
            case 10 or 11 or 12: // LF, VT, FF
                LineFeed();
                break;
            case 13: // CR
                CursorX = 0;
                _wrapPending = false;
                break;
        }
    }

    private void Escape(int c)
    {
        _state = State.Ground;
        switch (c)
        {
            case '[':
                _state = State.Csi;
                _params.Clear();
                _group.Clear();
                _number = -1;
                _private = '\0';
                break;
            case ']':
                _state = State.Osc;
                _osc.Clear();
                break;
            case 'P' or 'X' or '^' or '_':
                _state = State.IgnoreString;
                break;
            case '(' or ')' or '*' or '+':
                _state = State.Charset;
                break;
            case '7':
                _saved = (CursorX, CursorY, _pen);
                break;
            case '8':
                (CursorX, CursorY, _pen) = _saved;
                ClampCursor();
                break;
            case 'D':
                LineFeed();
                break;
            case 'E':
                CursorX = 0;
                LineFeed();
                break;
            case 'M':
                ReverseIndex();
                break;
            case 'c':
                Reset();
                break;
        }
    }

    private void Csi(int c)
    {
        if (c is >= '0' and <= '9')
        {
            _number = Math.Min(99999, (_number < 0 ? 0 : _number * 10) + (c - '0'));
            return;
        }

        if (c == ':')
        {
            _group.Add(_number);
            _number = -1;
            return;
        }

        if (c == ';')
        {
            EndGroup();
            return;
        }

        if (c is '?' or '>' or '<' or '=' && _params.Count == 0 && _group.Count == 0 && _number < 0)
        {
            _private = (char)c;
            return;
        }

        if (c is >= 0x20 and <= 0x2f) return; // intermediates: none of the handled sequences use them
        if (c == 0x1b) { _state = State.Escape; return; }
        if (c < 0x20) { Control(c); return; }
        EndGroup();
        _state = State.Ground;
        Dispatch((char)c);
    }

    private void EndGroup()
    {
        _group.Add(_number);
        _params.Add([.. _group]);
        _group.Clear();
        _number = -1;
    }

    /// <summary>Parameter <paramref name="i"/>, or <paramref name="fallback"/> when missing or 0.</summary>
    private int P(int i, int fallback = 1) => i < _params.Count && _params[i][0] > 0 ? _params[i][0] : fallback;

    private int Raw(int i) => i < _params.Count ? Math.Max(0, _params[i][0]) : 0;

    private void Dispatch(char final)
    {
        if (_private == '?')
        {
            if (final is 'h' or 'l')
                foreach (var group in _params) DecMode(group[0], final == 'h');
            return;
        }

        if (_private == '>')
        {
            if (final == 'c') _responses.Append("\u001b[>0;10;1c");
            return;
        }

        if (_private != '\0') return;

        _wrapPending = false;
        var lines = Lines;
        switch (final)
        {
            case '@':
                InsertCells(P(0));
                break;
            case 'A':
                CursorY = Math.Max(CursorY >= _top ? _top : 0, CursorY - P(0));
                break;
            case 'B' or 'e':
                CursorY = Math.Min(CursorY <= _bottom ? _bottom : Rows - 1, CursorY + P(0));
                break;
            case 'C' or 'a':
                CursorX = Math.Min(Cols - 1, CursorX + P(0));
                break;
            case 'D':
                CursorX = Math.Max(0, CursorX - P(0));
                break;
            case 'E':
                CursorX = 0;
                CursorY = Math.Min(Rows - 1, CursorY + P(0));
                break;
            case 'F':
                CursorX = 0;
                CursorY = Math.Max(0, CursorY - P(0));
                break;
            case 'G' or '`':
                CursorX = Math.Clamp(P(0) - 1, 0, Cols - 1);
                break;
            case 'H' or 'f':
                CursorY = Math.Clamp(P(0) - 1, 0, Rows - 1);
                CursorX = Math.Clamp(P(1) - 1, 0, Cols - 1);
                break;
            case 'd':
                CursorY = Math.Clamp(P(0) - 1, 0, Rows - 1);
                break;
            case 'J':
                switch (Raw(0))
                {
                    case 0:
                        Erase(lines[CursorY], CursorX, Cols);
                        for (var y = CursorY + 1; y < Rows; y++) Erase(lines[y], 0, Cols);
                        break;
                    case 1:
                        for (var y = 0; y < CursorY; y++) Erase(lines[y], 0, Cols);
                        Erase(lines[CursorY], 0, CursorX + 1);
                        break;
                    case 2:
                        for (var y = 0; y < Rows; y++) Erase(lines[y], 0, Cols);
                        break;
                    case 3:
                        Scrollback.Clear();
                        break;
                }

                break;
            case 'K':
                switch (Raw(0))
                {
                    case 0: Erase(lines[CursorY], CursorX, Cols); break;
                    case 1: Erase(lines[CursorY], 0, CursorX + 1); break;
                    case 2: Erase(lines[CursorY], 0, Cols); break;
                }

                break;
            case 'L':
                if (CursorY >= _top && CursorY <= _bottom) ScrollDown(CursorY, _bottom, P(0));
                break;
            case 'M':
                if (CursorY >= _top && CursorY <= _bottom) ScrollUp(CursorY, _bottom, P(0));
                break;
            case 'P':
                DeleteCells(P(0));
                break;
            case 'X':
                Erase(lines[CursorY], CursorX, Math.Min(Cols, CursorX + P(0)));
                break;
            case 'S':
                ScrollUp(_top, _bottom, P(0));
                break;
            case 'T':
                ScrollDown(_top, _bottom, P(0));
                break;
            case 'm':
                Sgr();
                break;
            case 'r':
                _top = Math.Clamp(P(0) - 1, 0, Rows - 1);
                _bottom = Math.Clamp(P(1, Rows) - 1, 0, Rows - 1);
                if (_top >= _bottom) { _top = 0; _bottom = Rows - 1; }
                CursorX = 0;
                CursorY = 0;
                break;
            case 's':
                _saved = (CursorX, CursorY, _pen);
                break;
            case 'u':
                (CursorX, CursorY, _pen) = _saved;
                ClampCursor();
                break;
            case 'h' or 'l':
                if (Raw(0) == 4) _insertMode = final == 'h';
                break;
            case 'n':
                if (Raw(0) == 6) _responses.Append($"\u001b[{CursorY + 1};{CursorX + 1}R");
                else if (Raw(0) == 5) _responses.Append("\u001b[0n");
                break;
            case 'c':
                _responses.Append("\u001b[?1;2c");
                break;
        }
    }

    private void DecMode(int mode, bool on)
    {
        switch (mode)
        {
            case 1: AppCursorKeys = on; break;
            case 7: _autowrap = on; break;
            case 25: CursorVisible = on; break;
            case 2004: BracketedPaste = on; break;
            case 47 or 1047 or 1049:
                if (on == AltScreen) return;
                if (on)
                {
                    if (mode == 1049) _savedMain = (CursorX, CursorY, _pen);
                    AltScreen = true;
                    foreach (var line in _alt) Erase(line, 0, Cols);
                }
                else
                {
                    AltScreen = false;
                    if (mode == 1049) { (CursorX, CursorY, _pen) = _savedMain; ClampCursor(); }
                }

                _top = 0;
                _bottom = Rows - 1;
                break;
        }
    }

    private void Sgr()
    {
        if (_params.Count == 0) { ResetPen(); return; }
        for (var i = 0; i < _params.Count; i++)
        {
            var g = _params[i];
            var code = Math.Max(0, g[0]);
            switch (code)
            {
                case 0: ResetPen(); break;
                case 1: _pen.Attr |= CellAttr.Bold; break;
                case 2: _pen.Attr |= CellAttr.Dim; break;
                case 3: _pen.Attr |= CellAttr.Italic; break;
                case 4:
                    if (g.Length > 1 && g[1] == 0) _pen.Attr &= ~CellAttr.Underline;
                    else _pen.Attr |= CellAttr.Underline;
                    break;
                case 7: _pen.Attr |= CellAttr.Inverse; break;
                case 21 or 22: _pen.Attr &= ~(CellAttr.Bold | CellAttr.Dim); break;
                case 23: _pen.Attr &= ~CellAttr.Italic; break;
                case 24: _pen.Attr &= ~CellAttr.Underline; break;
                case 27: _pen.Attr &= ~CellAttr.Inverse; break;
                case >= 30 and <= 37: _pen.Fg = code - 30; break;
                case 39: _pen.Fg = -1; break;
                case >= 40 and <= 47: _pen.Bg = code - 40; break;
                case 49: _pen.Bg = -1; break;
                case >= 90 and <= 97: _pen.Fg = code - 90 + 8; break;
                case >= 100 and <= 107: _pen.Bg = code - 100 + 8; break;
                case 38 or 48 or 58:
                    var colour = ExtendedColour(g, ref i);
                    if (colour is { } value)
                    {
                        if (code == 38) _pen.Fg = value;
                        else if (code == 48) _pen.Bg = value;
                    }

                    break;
            }
        }
    }

    /// <summary>38;5;n / 38;2;r;g;b (separate parameters) or 38:5:n / 38:2[:id]:r:g:b (one group).</summary>
    private int? ExtendedColour(int[] g, ref int i)
    {
        if (g.Length > 1)
        {
            if (g[1] == 5 && g.Length > 2) return Math.Clamp(g[2], 0, 255);
            if (g[1] == 2 && g.Length >= 5)
            {
                var o = g.Length >= 6 ? 3 : 2;
                return Rgb | (Byte(g[o]) << 16) | (Byte(g[o + 1]) << 8) | Byte(g[o + 2]);
            }

            return null;
        }

        if (i + 1 >= _params.Count) return null;
        var kind = _params[i + 1][0];
        if (kind == 5 && i + 2 < _params.Count)
        {
            i += 2;
            return Math.Clamp(_params[i][0], 0, 255);
        }

        if (kind == 2 && i + 4 < _params.Count)
        {
            var r = Byte(_params[i + 2][0]);
            var gg = Byte(_params[i + 3][0]);
            var b = Byte(_params[i + 4][0]);
            i += 4;
            return Rgb | (r << 16) | (gg << 8) | b;
        }

        return null;

        static int Byte(int v) => Math.Clamp(v, 0, 255);
    }

    private void Osc()
    {
        var s = _osc.ToString();
        var semi = s.IndexOf(';', StringComparison.Ordinal);
        if (semi > 0 && s[..semi] is "0" or "2") Title = s[(semi + 1)..];
    }

    private void Print(int rune)
    {
        var width = WideRune(rune) ? 2 : 1;
        if (_wrapPending && _autowrap)
        {
            CursorX = 0;
            LineFeed();
        }

        _wrapPending = false;
        if (width == 2 && CursorX == Cols - 1)
        {
            if (!_autowrap) return;
            Lines[CursorY][CursorX] = _pen with { Rune = 0 };
            CursorX = 0;
            LineFeed();
        }

        var line = Lines[CursorY];
        if (_insertMode) InsertCells(width);
        line[CursorX] = _pen with { Rune = rune };
        if (width == 2) line[CursorX + 1] = _pen with { Rune = -1 };
        if (CursorX + width >= Cols)
        {
            CursorX = Cols - 1;
            _wrapPending = true;
        }
        else
        {
            CursorX += width;
        }
    }

    /// <summary>East Asian wide and emoji code points take two cells (Nerd Font icons, in the private use area, one).</summary>
    public static bool WideRune(int r) =>
        r is >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0x303E or >= 0x3041 and <= 0x33FF or >= 0x3400 and <= 0x4DBF
            or >= 0x4E00 and <= 0x9FFF or >= 0xA000 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3 or >= 0xF900 and <= 0xFAFF
            or >= 0xFE30 and <= 0xFE4F or >= 0xFF00 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6 or >= 0x1F300 and <= 0x1F64F
            or >= 0x1F900 and <= 0x1F9FF or >= 0x20000 and <= 0x3FFFD;

    private void LineFeed()
    {
        _wrapPending = false;
        if (CursorY == _bottom) ScrollUp(_top, _bottom, 1);
        else if (CursorY < Rows - 1) CursorY++;
    }

    private void ReverseIndex()
    {
        _wrapPending = false;
        if (CursorY == _top) ScrollDown(_top, _bottom, 1);
        else if (CursorY > 0) CursorY--;
    }

    private void ScrollUp(int top, int bottom, int n)
    {
        var lines = Lines;
        n = Math.Min(n, bottom - top + 1);
        for (var k = 0; k < n; k++)
        {
            var gone = lines[top];
            if (!AltScreen && top == 0)
            {
                Scrollback.Add(gone);
                if (Scrollback.Count > MaxScrollback)
                {
                    Scrollback.RemoveAt(0);
                    ScrollbackDropped++;
                }

                gone = new Cell[Cols];
            }

            Array.Copy(lines, top + 1, lines, top, bottom - top);
            Erase(gone, 0, Cols);
            lines[bottom] = gone;
        }
    }

    private void ScrollDown(int top, int bottom, int n)
    {
        var lines = Lines;
        n = Math.Min(n, bottom - top + 1);
        for (var k = 0; k < n; k++)
        {
            var reused = lines[bottom];
            Array.Copy(lines, top, lines, top + 1, bottom - top);
            Erase(reused, 0, Cols);
            lines[top] = reused;
        }
    }

    private void InsertCells(int n)
    {
        var line = Lines[CursorY];
        n = Math.Min(n, Cols - CursorX);
        Array.Copy(line, CursorX, line, CursorX + n, Cols - CursorX - n);
        Erase(line, CursorX, CursorX + n);
    }

    private void DeleteCells(int n)
    {
        var line = Lines[CursorY];
        n = Math.Min(n, Cols - CursorX);
        Array.Copy(line, CursorX + n, line, CursorX, Cols - CursorX - n);
        Erase(line, Cols - n, Cols);
    }

    /// <summary>Blanks cells [from, to) with the pen's background (xterm's background colour erase).</summary>
    private void Erase(Cell[] line, int from, int to)
    {
        var blank = Cell.Blank with { Bg = _pen.Bg };
        for (var x = Math.Max(0, from); x < Math.Min(to, line.Length); x++) line[x] = blank;
    }

    private void ResetPen() => _pen = Cell.Blank;

    private void ClampCursor()
    {
        CursorX = Math.Clamp(CursorX, 0, Cols - 1);
        CursorY = Math.Clamp(CursorY, 0, Rows - 1);
        _wrapPending = false;
    }

    private void Reset()
    {
        ResetPen();
        _main = NewLines(Rows, Cols);
        _alt = NewLines(Rows, Cols);
        AltScreen = false;
        CursorX = CursorY = 0;
        _top = 0;
        _bottom = Rows - 1;
        _autowrap = true;
        _insertMode = false;
        CursorVisible = true;
        AppCursorKeys = false;
        BracketedPaste = false;
    }

    /// <summary>
    /// A new size. Lines are not re-wrapped (the shell redraws its prompt on SIGWINCH); when the screen gets shorter the
    /// top lines go to the scrollback so the cursor line stays.
    /// </summary>
    public void Resize(int cols, int rows)
    {
        cols = Math.Max(2, cols);
        rows = Math.Max(1, rows);
        if (cols == Cols && rows == Rows) return;
        var shift = Math.Max(0, CursorY - rows + 1);
        if (!AltScreen)
            for (var y = 0; y < shift; y++) Scrollback.Add(Fit(_main[y], cols));
        _main = Copy(_main, shift, rows, cols);
        _alt = Copy(_alt, AltScreen ? shift : 0, rows, cols);
        if (AltScreen) _savedMain.Y = Math.Clamp(_savedMain.Y - shift, 0, rows - 1);
        CursorY -= shift;
        Cols = cols;
        Rows = rows;
        _top = 0;
        _bottom = rows - 1;
        ClampCursor();
        Version++;
    }

    private static Cell[][] Copy(Cell[][] from, int skip, int rows, int cols)
    {
        var to = NewLines(rows, cols);
        for (var y = 0; y < rows && y + skip < from.Length; y++)
            to[y] = Fit(from[y + skip], cols);
        return to;
    }

    private static Cell[] Fit(Cell[] line, int cols)
    {
        var fitted = new Cell[cols];
        Array.Fill(fitted, Cell.Blank);
        Array.Copy(line, fitted, Math.Min(cols, line.Length));
        return fitted;
    }

    private static Cell[][] NewLines(int rows, int cols)
    {
        var lines = new Cell[rows][];
        for (var y = 0; y < rows; y++)
        {
            lines[y] = new Cell[cols];
            Array.Fill(lines[y], Cell.Blank);
        }

        return lines;
    }

    /// <summary>The text of a line (for tests and copying): blanks as spaces, trailing blanks trimmed.</summary>
    public static string Text(Cell[] line)
    {
        var sb = new StringBuilder();
        foreach (var c in line)
        {
            if (c.Rune == -1) continue;
            sb.Append(c.Rune == 0 ? " " : char.ConvertFromUtf32(c.Rune));
        }

        return sb.ToString().TrimEnd();
    }
}
