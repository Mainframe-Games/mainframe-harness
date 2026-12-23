using System.Text;
using MainframeEngine;
using MainframeEngine.UI.Rml;
using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Terminal;

namespace MainframeHarness.Ui;

/// <summary>
/// The Terminal tab: the user's login shell on a real PTY (<see cref="PtyShell"/>), drawn from an xterm screen
/// (<see cref="TerminalScreen"/>), one per project, as VS Code's integrated terminal. Keys go to a hidden input:
/// special keys and Ctrl+letters become escape sequences in <see cref="OnTerminalKey"/>, typed text is read from the
/// input each frame. The grid is sized from the panel's width and the window's height (the engine's RmlUi binding
/// does not report element sizes).
/// </summary>
internal sealed partial class HarnessUi
{
    private const float TermFontDp = 12f;
    private const float TermLineDp = 15f;
    private const int TermScrollbackShown = 400;
    private const string TermFg = "#d4d4d4";
    private const string TermBg = "#121418";

    private sealed class TerminalState(string cwd)
    {
        public string Cwd { get; } = cwd;
        public PtyShell? Shell { get; set; }
        public TerminalScreen Screen { get; set; } = new(80, 24);
        public bool Exited { get; set; }
        public int RenderedVersion { get; set; } = -1;
        public bool RenderedFocus { get; set; }
        public Dictionary<long, string> ScrollbackRml { get; } = [];
    }

    private static readonly string[] Palette = BuildPalette();
    private readonly Dictionary<ProjectState, TerminalState> _terminals = [];
    private static readonly List<byte[]> TermFontData = []; // pinned for the process: RmlUi may keep pointers into it
    private static bool _termFontLoaded;
    private static bool _termFontMissing;
    private static float _termCharEm = 0.602f; // Menlo and Meslo: 1233 / 2048
    private bool _injectingEditKey;
    private bool _pastePending;

    private void RegisterTerminalActions(Action<string, Action<string?>> on)
    {
        on("show-terminal", _ =>
        {
            _gitViewOpen = false;
            _sideTab = "term";
            ApplyViewState();
            if (CurrentTerminal is { } t) EnsureShell(t);
            FocusTerminal();
        });
        on("claude-login", _ =>
        {
            _actions["show-terminal"](null);
            CurrentTerminal?.Shell?.Write(AuthError.LoginCommand + "\n");
        });
        on("codex-login", _ =>
        {
            _modelMenuOpen = false;
            _codexTime = default; // the next look at the menu asks Codex again
            RenderModel();
            _actions["show-terminal"](null);
            CurrentTerminal?.Shell?.Write(AuthError.CodexLoginCommand + "\n");
        });
        on("term-focus", _ => FocusTerminal());
        on("term-restart", _ => { if (CurrentTerminal is { } t) RestartShell(t); FocusTerminal(); });
        on("term-clear", _ =>
        {
            if (CurrentTerminal is not { } t) return;
            t.Screen.Feed("\u001b[3J");
            t.ScrollbackRml.Clear();
            t.Shell?.Write("\u000c"); // Ctrl+L: the shell clears and redraws its prompt
            FocusTerminal();
        });
    }

    private TerminalState? CurrentTerminal
    {
        get
        {
            if (_current is not { } p) return null;
            if (!_terminals.TryGetValue(p, out var t))
                _terminals[p] = t = new TerminalState(p.Info.Path);
            return t;
        }
    }

    private void FocusTerminal()
    {
        if (_termFontMissing) GetElementById("term-out")?.Element.SetProperty("font-family", "JetBrains Mono");
        GetElementById("term-capture")?.Focus();
        if (CurrentTerminal is { } t) t.RenderedVersion = -1;
    }

    private void EnsureShell(TerminalState t)
    {
        if (t.Shell is not null || t.Exited) return;
        try
        {
            t.Shell = PtyShell.Start(t.Cwd);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            t.Screen.Feed($"Could not start the shell: {e.Message}\r\n");
            t.Exited = true;
        }
    }

    private static void RestartShell(TerminalState t)
    {
        t.Shell?.Dispose();
        t.Shell = null;
        t.Exited = false;
        t.Screen = new TerminalScreen(t.Screen.Cols, t.Screen.Rows);
        t.ScrollbackRml.Clear();
        t.RenderedVersion = -1;
        t.Shell = PtyShell.Start(t.Cwd);
    }

    /// <summary>
    /// The user's Nerd Font Mono (prompt icons) if installed, else Menlo, as the RmlUi family "TermMono". Runs before the
    /// document loads: RmlUi keeps a failed face lookup for elements styled before the face exists.
    /// </summary>
    public static void LoadTerminalFont()
    {
        if (_termFontLoaded) return;
        _termFontLoaded = true;
        var userFonts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Fonts");
        var regular = (Directory.Exists(userFonts) ? Directory.GetFiles(userFonts, "*NerdFontMono-Regular.ttf") : [])
            .OrderBy(f => Path.GetFileName(f).StartsWith("Meslo", StringComparison.Ordinal) ? 0 : 1).ThenBy(f => f, StringComparer.Ordinal)
            .FirstOrDefault() ?? (File.Exists("/System/Library/Fonts/Menlo.ttc") ? "/System/Library/Fonts/Menlo.ttc" : null);
        if (regular is null)
        {
            _termFontMissing = true;
            return;
        }

        try
        {
            var data = PinnedFile(regular);
            RmlCore.LoadFontFace(data, "TermMono", RmlFontStyle.Normal, 400);
            var bold = regular.Replace("-Regular.ttf", "-Bold.ttf", StringComparison.Ordinal);
            if (bold != regular && File.Exists(bold))
                RmlCore.LoadFontFace(PinnedFile(bold), "TermMono", RmlFontStyle.Normal, 700);
            if (FontMetrics.MonoAdvanceEm(data) is { } em) _termCharEm = em;
        }
        catch (Exception e) when (e is IOException or RmlException)
        {
            _termFontMissing = true;
        }
    }

    private static byte[] PinnedFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var pinned = GC.AllocateUninitializedArray<byte>(bytes.Length, pinned: true);
        bytes.CopyTo(pinned, 0);
        TermFontData.Add(pinned);
        return pinned;
    }

    /// <summary>Keys for the shell: special keys and Ctrl+letters; false lets typed text reach the hidden input.</summary>
    private bool OnTerminalKey(RmlEvent e)
    {
        if (_injectingEditKey || CurrentTerminal is not { } t) return false;
        var key = (RmlKey)e.GetParameter("key_identifier", 0);
        var ctrl = e.GetParameter("ctrl_key", 0) != 0;
        var shift = e.GetParameter("shift_key", 0) != 0;
        if (t.Exited || t.Shell is null)
        {
            if (key is RmlKey.Return or RmlKey.NumpadEnter) { RestartShell(t); return true; }
            return false;
        }

        var app = t.Screen.AppCursorKeys;
        string? seq = key switch
        {
            RmlKey.Return or RmlKey.NumpadEnter => "\r",
            RmlKey.Back => "\u007f",
            RmlKey.Tab => shift ? "\u001b[Z" : "\t",
            RmlKey.Escape => "\u001b",
            RmlKey.Up => app ? "\u001bOA" : "\u001b[A",
            RmlKey.Down => app ? "\u001bOB" : "\u001b[B",
            RmlKey.Right => app ? "\u001bOC" : "\u001b[C",
            RmlKey.Left => app ? "\u001bOD" : "\u001b[D",
            RmlKey.Home => app ? "\u001bOH" : "\u001b[H",
            RmlKey.End => app ? "\u001bOF" : "\u001b[F",
            RmlKey.Prior => "\u001b[5~",
            RmlKey.Next => "\u001b[6~",
            RmlKey.Insert => "\u001b[2~",
            RmlKey.Delete => "\u001b[3~",
            _ => null,
        };
        if (ctrl && key >= RmlKey.A && key <= RmlKey.Z)
            seq = ((char)(key - RmlKey.A + 1)).ToString();
        else if (ctrl && key == RmlKey.Space)
            seq = "\0";
        if (seq is null) return false;
        SendTypedText(t); // text typed this frame goes before the key
        t.Shell.Write(seq);
        return true;
    }

    private void TickTerminal()
    {
        foreach (var t in _terminals.Values)
        {
            if (t.Shell is not { } shell) continue;
            shell.Drain(chunk => t.Screen.Feed(chunk));
            if (t.Screen.TakeResponses() is { Length: > 0 } reply) shell.Write(reply);
            if (shell.HasExited)
            {
                shell.Dispose();
                t.Shell = null;
                t.Exited = true;
                t.Screen.Feed("\r\n\u001b[2m[Process completed. Press Enter to restart.]\u001b[0m");
            }
        }

        if (_sideTab != "term" || _gitViewOpen || CurrentTerminal is not { } current) return;
        EnsureShell(current);
        SendTypedText(current);
        FitTerminal(current);
        var focused = Parent is UiLayer { Context: { } c } && c.FocusElement is { IsNull: false } f && f.Id == "term-capture";
        if (current.Screen.Version != current.RenderedVersion || focused != current.RenderedFocus)
            RenderTerminal(current, focused);
    }

    /// <summary>Typed text lands in the hidden input; it goes to the shell (bracketed when pasted) and the input empties.</summary>
    private void SendTypedText(TerminalState t)
    {
        if (GetElementById("term-capture") is not { } input || input.Value is not { Length: > 0 } text) return;
        input.Value = "";
        if (t.Shell is null) return;
        if (_pastePending && t.Screen.BracketedPaste) text = $"\u001b[200~{text}\u001b[201~";
        _pastePending = false;
        t.Shell.Write(text);
    }

    private void FitTerminal(TerminalState t)
    {
        if (Parent is not UiLayer { Context: { } c } || c.Height <= 0) return;
        var ratio = c.DensityIndependentPixelRatio;
        var cellPx = MathF.Max(1f, MathF.Round(_termCharEm * TermFontDp * ratio));
        var widthDp = (_settings.PanelSizes.TryGetValue("side", out var side) ? side : Splits["side"].Default) - 31f;
        var heightDp = c.Height / ratio - 165f;
        var cols = Math.Max(20, (int)(widthDp * ratio / cellPx));
        var rows = Math.Max(4, (int)(heightDp / TermLineDp));
        if (cols == t.Screen.Cols && rows == t.Screen.Rows) return;
        t.Screen.Resize(cols, rows);
        t.ScrollbackRml.Clear();
        t.Shell?.Resize(cols, rows);
    }

    private void RenderTerminal(TerminalState t, bool focused)
    {
        t.RenderedVersion = t.Screen.Version;
        t.RenderedFocus = focused;
        var s = t.Screen;
        var sb = new StringBuilder(16384);
        if (!s.AltScreen)
        {
            var first = Math.Max(0, s.Scrollback.Count - TermScrollbackShown);
            for (var i = first; i < s.Scrollback.Count; i++)
            {
                var key = s.ScrollbackDropped + i;
                if (!t.ScrollbackRml.TryGetValue(key, out var rml))
                    t.ScrollbackRml[key] = rml = LineRml(s.Scrollback[i], -1, false);
                sb.Append(rml);
            }

            if (t.ScrollbackRml.Count > TermScrollbackShown * 2)
                foreach (var stale in t.ScrollbackRml.Keys.Where(k => k < s.ScrollbackDropped + first).ToList())
                    t.ScrollbackRml.Remove(stale);
        }

        for (var y = 0; y < s.Rows; y++)
            sb.Append(LineRml(s.Lines[y], y == s.CursorY && s.CursorVisible && !t.Exited ? s.CursorX : -1, focused));
        sb.Append("<div id=\"term-end\"></div>");
        SetRml("term-out", sb.ToString());
        SetText("term-cwd", s.Title is { Length: > 0 } title ? title : t.Cwd.Replace(Home, "~", StringComparison.Ordinal));
        GetElementById("term-end")?.Element.ScrollIntoView(false);
    }

    /// <summary>One screen line as RML: runs of equal colour and attributes as styled spans, the cursor cell inverted.</summary>
    private static string LineRml(Cell[] line, int cursorX, bool focused)
    {
        var end = line.Length;
        while (end > 0 && end - 1 != cursorX && line[end - 1].Rune == 0 && line[end - 1].Bg == -1) end--;
        var sb = new StringBuilder("<div class=\"tl\">");
        var x = 0;
        while (x < end)
        {
            var c = line[x];
            var isCursor = x == cursorX;
            var runEnd = x + 1;
            if (!isCursor)
                while (runEnd < end && runEnd != cursorX && Same(line[runEnd], c)) runEnd++;
            var (fg, bg) = Colours(c);
            if (isCursor)
                (fg, bg) = focused ? (TermBg, TermFg) : (fg, "#4b5160");
            sb.Append("<span style=\"color: ").Append(fg);
            if (bg is not null) sb.Append("; background-color: ").Append(bg);
            if (c.Attr.HasFlag(CellAttr.Bold)) sb.Append("; font-weight: bold");
            if (c.Attr.HasFlag(CellAttr.Italic)) sb.Append("; font-style: italic");
            if (c.Attr.HasFlag(CellAttr.Underline)) sb.Append("; text-decoration: underline");
            sb.Append("\">");
            for (var i = x; i < runEnd; i++)
            {
                var r = line[i].Rune;
                switch (r)
                {
                    case -1: break;
                    case 0 or ' ': sb.Append("&#160;"); break; // RmlUi drops whitespace-only spans
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    default: sb.Append(char.ConvertFromUtf32(r)); break;
                }
            }

            sb.Append("</span>");
            x = runEnd;
        }

        return sb.Append("</div>").ToString();

        static bool Same(Cell a, Cell b) => a.Fg == b.Fg && a.Bg == b.Bg && a.Attr == b.Attr;
    }

    private static (string Fg, string? Bg) Colours(Cell c)
    {
        var fg = c.Fg < 0 ? TermFg : Colour(c.Fg);
        var bg = c.Bg < 0 ? null : Colour(c.Bg);
        if (c.Attr.HasFlag(CellAttr.Inverse)) (fg, bg) = (bg ?? TermBg, fg);
        if (c.Attr.HasFlag(CellAttr.Dim)) fg += "99";
        return (fg, bg);
    }

    private static string Colour(int value) =>
        (value & TerminalScreen.Rgb) != 0 ? $"#{value & 0xFFFFFF:x6}" : Palette[Math.Clamp(value, 0, 255)];

    /// <summary>VS Code's dark ANSI colours, then xterm's 6×6×6 cube and grey ramp.</summary>
    private static string[] BuildPalette()
    {
        string[] ansi =
        [
            "#000000", "#cd3131", "#0dbc79", "#e5e510", "#2472c8", "#bc3fbc", "#11a8cd", "#e5e5e5",
            "#666666", "#f14c4c", "#23d18b", "#f5f543", "#3b8eea", "#d670d6", "#29b8db", "#e5e5e5",
        ];
        var p = new string[256];
        ansi.CopyTo(p, 0);
        int[] level = [0, 95, 135, 175, 215, 255];
        for (var i = 0; i < 216; i++)
            p[16 + i] = $"#{level[i / 36]:x2}{level[i / 6 % 6]:x2}{level[i % 6]:x2}";
        for (var i = 0; i < 24; i++)
        {
            var v = 8 + 10 * i;
            p[232 + i] = $"#{v:x2}{v:x2}{v:x2}";
        }

        return p;
    }

    private void StopTerminals()
    {
        foreach (var t in _terminals.Values) t.Shell?.Dispose();
        _terminals.Clear();
    }
}
