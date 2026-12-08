using System.Text;
using System.Text.RegularExpressions;
using MainframeHarness.Core.Just;

namespace MainframeHarness.Ui;

/// <summary>
/// The Terminal tab: a shell console per project. Each line runs as <c>zsh -lc</c> in the tab's folder; <c>cd</c> and
/// <c>clear</c> are handled here so the folder persists. Not a terminal emulator: full-screen programs (vim, htop) and
/// interactive prompts need Terminal.app (Go › Open in Terminal).
/// </summary>
internal sealed partial class HarnessUi
{
    private const int TerminalMaxLines = 2000;

    private sealed class TerminalState(string cwd)
    {
        public string Cwd { get; set; } = cwd;
        public List<string> Lines { get; } = [];
        public List<string> History { get; } = [];
        public int HistoryIndex { get; set; }
        public RunningCommand? Command { get; set; }
        public bool Dirty { get; set; } = true;
    }

    private readonly Dictionary<ProjectState, TerminalState> _terminals = [];
    private readonly List<string> _termBuffer = [];

    [GeneratedRegex(@"\x1B(\[[0-9;?]*[ -/]*[@-~]|\][^\x07]*(\x07|\x1B\\)|[@-Z\\-_])")]
    private static partial Regex AnsiEscape();

    private void RegisterTerminalActions(Action<string, Action<string?>> on)
    {
        on("show-terminal", _ =>
        {
            if (_gitViewOpen) { _gitViewOpen = false; }
            _sideTab = "term";
            ApplyViewState();
            RenderTerminal();
            GetElementById("term-input")?.Focus();
        });
        on("term-stop", _ => { if (CurrentTerminal is { Command: { } c }) c.Kill(); });
        on("term-clear", _ => { if (CurrentTerminal is { } t) { t.Lines.Clear(); t.Dirty = true; } });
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

    /// <summary>Enter in the terminal input: runs the line. Up/Down walk the history.</summary>
    private bool OnTerminalKey(MainframeEngine.UI.Rml.RmlKey key)
    {
        if (CurrentTerminal is not { } t || GetElementById("term-input") is not { } input) return false;
        switch (key)
        {
            case MainframeEngine.UI.Rml.RmlKey.Return or MainframeEngine.UI.Rml.RmlKey.NumpadEnter:
                var line = input.Value?.Trim() ?? "";
                input.Value = "";
                RunTerminalLine(t, line);
                return true;
            case MainframeEngine.UI.Rml.RmlKey.Up or MainframeEngine.UI.Rml.RmlKey.Down when t.History.Count > 0:
                t.HistoryIndex = Math.Clamp(t.HistoryIndex + (key == MainframeEngine.UI.Rml.RmlKey.Up ? -1 : 1), 0, t.History.Count);
                input.Value = t.HistoryIndex < t.History.Count ? t.History[t.HistoryIndex] : "";
                return true;
            default:
                return false;
        }
    }

    private void RunTerminalLine(TerminalState t, string line)
    {
        t.Dirty = true;
        if (line.Length == 0) return;
        t.History.Remove(line);
        t.History.Add(line);
        t.HistoryIndex = t.History.Count;
        t.Lines.Add("\u0001" + line); // a prompt line (styled by RenderTerminal)
        if (line == "clear") { t.Lines.Clear(); return; }
        if (line == "cd" || line.StartsWith("cd ", StringComparison.Ordinal))
        {
            var target = line.Length <= 3 ? Home : line[3..].Trim().Trim('"', '\'').Replace("~", Home, StringComparison.Ordinal);
            var full = Path.GetFullPath(Path.Combine(t.Cwd, target));
            if (Directory.Exists(full)) t.Cwd = full;
            else t.Lines.Add($"cd: no such directory: {target}");
            return;
        }

        if (t.Command is { HasExited: false })
        {
            t.Lines.Add("A command is still running: stop it first.");
            return;
        }

        t.Command?.Dispose();
        try
        {
            t.Command = RunningCommand.Start("/bin/zsh", ["-lc", line + " 2>&1"], t.Cwd);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            t.Lines.Add(e.Message);
        }
    }

    private void TickTerminal()
    {
        foreach (var t in _terminals.Values)
        {
            if (t.Command is not { } c) continue;
            _termBuffer.Clear();
            if (c.DrainLines(_termBuffer) > 0)
            {
                foreach (var l in _termBuffer) t.Lines.Add(AnsiEscape().Replace(l, ""));
                t.Dirty = true;
            }

            if (c.HasExited && c.ExitCode is { } code)
            {
                if (code != 0) t.Lines.Add($"\u0002exit {code}");
                c.Dispose();
                t.Command = null;
                t.Dirty = true;
            }

            if (t.Lines.Count > TerminalMaxLines) t.Lines.RemoveRange(0, t.Lines.Count - TerminalMaxLines);
        }

        if (_sideTab == "term" && CurrentTerminal is { Dirty: true }) RenderTerminal();
    }

    private void RenderTerminal()
    {
        if (CurrentTerminal is not { } t) return;
        t.Dirty = false;
        var sb = new StringBuilder();
        var cwd = Markup.E(t.Cwd.Replace(Home, "~", StringComparison.Ordinal));
        foreach (var line in t.Lines)
        {
            if (line.StartsWith('\u0001')) sb.Append($"<div class=\"tl\"><span class=\"c-green\">$</span> {Markup.E(line[1..])}</div>");
            else if (line.StartsWith('\u0002')) sb.Append($"<div class=\"tl c-red\">{Markup.E(line[1..])}</div>");
            else sb.Append($"<div class=\"tl\">{Markup.E(line)}</div>");
        }

        if (t.Lines.Count == 0)
            sb.Append("<div class=\"dim\">A shell in this project. Each line runs with zsh; cd and clear work, Up/Down recall.</div>");
        sb.Append("<div id=\"term-end\"></div>");
        SetRml("term-out", sb.ToString());
        SetText("term-cwd", (t.Command is { HasExited: false } ? "running… " : "") + t.Cwd.Replace(Home, "~", StringComparison.Ordinal));
        _ = cwd;
        GetElementById("term-end")?.Element.ScrollIntoView(false);
    }
}
