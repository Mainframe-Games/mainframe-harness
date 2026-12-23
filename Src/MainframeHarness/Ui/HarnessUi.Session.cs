using System.Globalization;
using System.Text;
using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Codex;

namespace MainframeHarness.Ui;

/// <summary>
/// The side panel's Session tab: what the live session runs with (model, permission mode, context window,
/// working directory) and what it is doing now (subagents, background tasks, skills), plus its memory and MCP servers.
/// Everything here comes off the stream the session already reads — system/init and the turn results.
/// </summary>
internal sealed partial class HarnessUi
{
    private void RegisterSessionPanelActions(Action<string, Action<string?>> on) =>
        on("open-path", arg =>
        {
            if (arg is not null) _ui.Run(() => _launcher.OpenInVsCodeAsync(arg), r => ReportResult(r, null));
        });

    private void RenderSessionPanel()
    {
        if (_current?.Active is not { } s)
        {
            SetRml("side-session", "<div class=\"dim\">No session yet. Send a message below to start one.</div>");
            return;
        }

        var sb = new StringBuilder();
        AppendSessionHeader(sb, s);
        AppendRunning(sb, s);
        AppendBackground(sb, s);
        AppendSkillsUsed(sb, s);
        AppendMemory(sb, s);
        AppendMcp(sb, s);
        if (s.Context is { } ctx)
            sb.Append($"<div class=\"dim small\" style=\"margin-top: 12dp;\">{ctx.Skills.Count} skills · {ctx.Agents.Count} agents · {ctx.Plugins.Count} plugins available</div>");
        SetRml("side-session", sb.ToString());
    }

    private void AppendSessionHeader(StringBuilder sb, AgentSession s)
    {
        var model = s is CodexSession ? "ChatGPT · " + CodexModelName(s) : s.Model is { Length: > 0 } m ? ClaudeModels.DisplayName(m) : "default model";
        var mode = s.Context?.PermissionMode ?? s.Options.PermissionMode ?? "default";
        sb.Append($"<div class=\"row\"><div class=\"spacer ellipsis\" style=\"font-weight: bold;\">{Markup.E(model)}</div>")
          .Append($"<div class=\"dim small\">{Markup.E(mode)}{(s.ReportsCost ? $" · ${s.TotalCostUsd:0.00}" : "")}</div></div>");

        sb.Append("<div class=\"row label\" style=\"margin-top: 8dp;\"><div class=\"spacer\">CONTEXT</div>");
        if (s.Usage is { ContextWindow: > 0 } u)
        {
            var pct = (int)Math.Clamp(u.ContextTokens * 100 / u.ContextWindow, 0, 100);
            var cls = pct >= 90 ? " hot" : pct >= 70 ? " warn" : "";
            sb.Append($"<div>{Tokens(u.ContextTokens)} / {Tokens(u.ContextWindow)}</div></div>")
              .Append($"<div class=\"ctx\"><div class=\"ctx-fill{cls}\" style=\"width: {pct}%;\"></div></div>");
        }
        else
            sb.Append("<div class=\"dim\">--</div></div>");

        var cwd = s.Context?.Cwd ?? s.Options.WorkingDirectory;
        if (cwd.Length > 0)
            sb.Append($"<div class=\"mono small dim ellipsis\">{Markup.E(cwd.Replace(Home, "~", StringComparison.Ordinal))}</div>");
    }

    private void AppendRunning(StringBuilder sb, AgentSession s)
    {
        var running = s.Items.Where(i => i is { Kind: TranscriptKind.Tool, ToolStatus: ToolStatus.Running, Background: false }
            && i.ToolName is "Task" or "Agent" or "Skill").ToList();
        if (running.Count == 0)
            return;
        sb.Append($"<div class=\"label\" style=\"margin-top: 12dp;\">RUNNING · {running.Count}</div>");
        foreach (var item in running.AsEnumerable().Reverse().Take(8))
            sb.Append($"<div class=\"tool row\">{Markup.Pending}<div class=\"spacer ellipsis\" style=\"margin-left: 8dp;\">")
              .Append($"<b>{Markup.E(item.ToolName ?? "")}</b> {Markup.E(Markup.Trim(ToolArg(item), 60))}</div></div>");
    }

    /// <summary>
    /// Shells the model sent to the background. Their tool call returns as soon as the shell starts, so the transcript
    /// cannot say whether one is still going: this lists what was started, not what is still running.
    /// </summary>
    private static void AppendBackground(StringBuilder sb, AgentSession s)
    {
        var started = s.Items.Where(i => i is { Kind: TranscriptKind.Tool, Background: true }).ToList();
        if (started.Count == 0)
            return;
        sb.Append($"<div class=\"label\" style=\"margin-top: 12dp;\">BACKGROUND · {started.Count} started</div>");
        foreach (var item in started.AsEnumerable().Reverse().Take(6))
            sb.Append($"<div class=\"tool row\">{Markup.Icon("terminal", "ic-sm")}")
              .Append($"<div class=\"spacer ellipsis\" style=\"margin-left: 8dp;\">{Markup.E(Markup.Trim(ToolArg(item), 60))}</div></div>");
    }

    private void AppendSkillsUsed(StringBuilder sb, AgentSession s)
    {
        var skills = new List<(string Name, ToolStatus Status)>();
        foreach (var item in s.Items)
        {
            // A skill reaches a session two ways: the model calls the Skill tool, or the user types its slash command.
            var name = item switch
            {
                { Kind: TranscriptKind.Tool, ToolName: "Skill" } => ToolArg(item),
                { Kind: TranscriptKind.User } => SlashCommand(item.Text),
                _ => "",
            };
            if (name.Length > 0 && !skills.Any(x => x.Name == name))
                skills.Add((name, item.Kind == TranscriptKind.User ? ToolStatus.Ok : item.ToolStatus));
        }

        if (skills.Count == 0)
            return;
        sb.Append($"<div class=\"label\" style=\"margin-top: 12dp;\">SKILLS USED · {skills.Count}</div>");
        skills.Reverse();
        foreach (var (name, status) in skills.Take(8))
        {
            var mark = status switch { ToolStatus.Ok => Markup.Ok, ToolStatus.Error => Markup.Fail, _ => Markup.Pending };
            sb.Append($"<div class=\"tool row\">{mark}<div class=\"spacer ellipsis\" style=\"margin-left: 8dp;\">{Markup.E(name)}</div></div>");
        }
    }

    private string _memoryRml = "";
    private string _memoryKey = "";
    private DateTime _memoryTime;

    /// <summary>
    /// The memory block costs a directory listing per path, and the panel is rebuilt every frame: cache it, and only
    /// look at the disk again when the project or its memory paths change, or every few seconds.
    /// </summary>
    private void AppendMemory(StringBuilder sb, AgentSession s)
    {
        var key = (_current?.Info.Path ?? "") + "\n" + string.Join('\n', s.Context?.MemoryPaths ?? []);
        if (key == _memoryKey && (DateTime.UtcNow - _memoryTime).TotalSeconds < 5)
        {
            sb.Append(_memoryRml);
            return;
        }

        _memoryKey = key;
        _memoryTime = DateTime.UtcNow;
        var rows = new StringBuilder();
        if (_current is { } p)
            foreach (var name in (string[])["AGENTS.md", "CLAUDE.md"])
            {
                var path = Path.Combine(p.Info.Path, name);
                if (File.Exists(path))
                    rows.Append($"<div class=\"doc-link row\" {Markup.Act("open-path", path)}>{Markup.Icon("file", "ic-sm")}")
                        .Append($"<div style=\"margin-left: 8dp;\">{Markup.E(name)}</div></div>");
            }

        foreach (var dir in s.Context?.MemoryPaths ?? [])
        {
            var count = SessionMemory.Files(dir).Count;
            rows.Append($"<div class=\"row\"><div class=\"mono small dim spacer ellipsis\">{Markup.E(dir.Replace(Home, "~", StringComparison.Ordinal))}</div>")
                .Append($"<div class=\"dim small\" style=\"flex: 0 0 auto; margin-left: 8dp;\">{count} {(count == 1 ? "file" : "files")}</div></div>");
        }

        _memoryRml = rows.Length > 0 ? "<div class=\"label\" style=\"margin-top: 12dp;\">MEMORY</div>" + rows : "";
        sb.Append(_memoryRml);
    }

    private static void AppendMcp(StringBuilder sb, AgentSession s)
    {
        if (s.Context is not { McpServers.Count: > 0 } ctx)
            return;
        var ok = ctx.McpServers.Count(x => x.Status == "connected");
        var bad = ctx.McpServers.Where(x => x.Status != "connected").ToList();
        var summary = bad.Count == 0 ? $"{ok} connected" : $"{ok} connected · {bad.Count} not";
        sb.Append($"<div class=\"row label\" style=\"margin-top: 12dp;\"><div class=\"spacer\">MCP</div><div>{Markup.E(summary)}</div></div>");
        foreach (var server in bad.Take(6))
        {
            var mark = server.Status == "failed" ? Markup.Fail : Markup.Pending;
            sb.Append($"<div class=\"tool row\">{mark}<div class=\"spacer ellipsis\" style=\"margin-left: 8dp;\">{Markup.E(server.Name)}</div>")
              .Append($"<div class=\"dim small\" style=\"flex: 0 0 auto; margin-left: 8dp;\">{Markup.E(server.Status)}</div></div>");
        }
    }

    /// <summary>The skill a message invoked: its first word when that is a bare slash command, else "".</summary>
    private static string SlashCommand(string text)
    {
        var first = text.TrimStart().Split((char[])[' ', '\n'], 2)[0];
        if (first.Length < 2 || first[0] != '/')
            return "";
        return first[1..].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ':') ? first : "";
    }

    /// <summary>"12k", "200k", "840" — token counts at side-panel width.</summary>
    private static string Tokens(long n) =>
        n >= 1000 ? (n / 1000).ToString(CultureInfo.InvariantCulture) + "k" : n.ToString(CultureInfo.InvariantCulture);
}
