using System.Text;
using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Docs;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Ui;

/// <summary>
/// Claude Code sessions: one tab per <see cref="ClaudeSession"/> (a <c>claude</c> process in stream-json mode), the
/// transcript, the permission bar and the composer. Sessions are Claude Code's own: the empty state lists the ones in
/// its session store for the project, and open tabs are resumed with <c>--resume</c> on the next start.
/// </summary>
internal sealed partial class HarnessUi
{
    private const int TranscriptMaxItems = 250;
    private readonly HashSet<string> _expandedTools = new(StringComparer.Ordinal);
    private readonly HashSet<ClaudeSession> _sessionsWithSavedId = [];
    private ClaudeSession? _renderedSession;
    private long _renderedVersion = -1;
    private bool _pushToTalk;

    private void RegisterSessionActions(Action<string, Action<string?>> on)
    {
        on("session-select", arg =>
        {
            if (_current is { } p && int.TryParse(arg, out var i) && i >= 0 && i < p.Sessions.Count)
            {
                p.ActiveSession = i;
                CloseDoc();
                RenderSessions(force: true);
            }
        });
        on("session-close", arg =>
        {
            if (_current is not { } p || !int.TryParse(arg, out var i) || i < 0 || i >= p.Sessions.Count) return;
            var s = p.Sessions[i];
            s.Dispose();
            p.Sessions.RemoveAt(i);
            _sessionsWithSavedId.Remove(s);
            if (p.ActiveSession >= p.Sessions.Count) p.ActiveSession = p.Sessions.Count - 1;
            SaveSettings();
            RenderSessions(force: true);
            RenderProjects();
        });
        on("session-new", _ =>
        {
            if (CurrentPath is { } path) NewSession(path, null);
        });
        on("session-resume", arg =>
        {
            if (_current is not { } p || arg is null) return;
            var stored = p.StoredSessions.FirstOrDefault(s => s.Id == arg);
            // Resume into the empty tab when there is one, else a new tab.
            if (p.Active is { } a && a.Items.Count == 0 && a.SessionId is null)
            {
                a.Dispose();
                p.Sessions.RemoveAt(p.ActiveSession);
            }

            var session = NewSession(p.Info.Path, arg);
            if (stored is not null)
                LoadSessionHistory(session, stored.Path);
        });
        on("send", _ =>
        {
            if (_current?.Active is { State: SessionState.Working } s) s.Interrupt();
            else SendComposer();
        });
        on("allow-tools", _ =>
        {
            if (_current?.Active is { } s && s.PendingPermissionTools.Count > 0)
            {
                s.AllowAndRetry(s.PendingPermissionTools);
                RenderSessions(force: true);
            }
        });
        on("dismiss-permission", _ => SetHidden("permission-bar", true));
        on("tool-toggle", arg =>
        {
            if (arg is null) return;
            if (!_expandedTools.Remove(arg)) _expandedTools.Add(arg);
            RenderSessions(force: true, scroll: false);
        });
    }

    private ClaudeSessionOptions OptionsFor(string cwd, string? resumeId) => new()
    {
        WorkingDirectory = cwd,
        PermissionMode = string.IsNullOrEmpty(_settings.PermissionMode) ? null : _settings.PermissionMode,
        Model = string.IsNullOrEmpty(_settings.Model) ? null : _settings.Model,
        ResumeSessionId = resumeId,
        ClaudePath = ToolPath.Resolve("claude"),
        AllowBypassPermissions = _settings.AllowBypassPermissions,
    };

    /// <summary>Opens a new session tab in the current project, working in <paramref name="cwd"/> (the project or one of its worktrees).</summary>
    private ClaudeSession NewSession(string cwd, string? resumeId)
    {
        var p = _current!;
        var session = new ClaudeSession(OptionsFor(cwd, resumeId));
        p.Sessions.Add(session);
        p.ActiveSession = p.Sessions.Count - 1;
        CloseDoc();
        RenderSessions(force: true);
        GetElementById("composer-input")?.Focus();
        return session;
    }

    /// <summary>A session in a worktree of the current project (from the Git view).</summary>
    private void OpenSessionIn(string cwd)
    {
        if (_current is null) return;
        var existing = _current.Sessions.FindIndex(s => PathEquals(s.Options.WorkingDirectory, cwd));
        if (existing >= 0)
            _current.ActiveSession = existing;
        else
            NewSession(cwd, null);
        _gitViewOpen = false;
        ApplyViewState();
        RenderSessions(force: true);
    }

    private void LoadSessionHistory(ClaudeSession session, string transcriptPath) =>
        _ui.Run(() => Task.Run(() => ClaudeSessionStore.LoadTranscript(transcriptPath)), items =>
        {
            if (session.Items.Count == 0)
                session.LoadHistory(items);
            RenderSessions(force: true);
        });

    /// <summary>Re-opens the tabs saved for the project and lists Claude Code's stored sessions for it.</summary>
    private void RestoreSessions(ProjectState p)
    {
        var path = p.Info.Path;
        _ui.Run(() => Task.Run(() => ClaudeSessionStore.List(path)), list =>
        {
            p.StoredSessions = list;
            if (p == _current && _options.LatestSession && p.Sessions.Count == 0 && list.Count > 0)
                _actions["session-resume"](list[0].Id);
            if (p == _current) RenderSessions(force: true);
        });

        if (p.Sessions.Count > 0 || !_settings.OpenSessions.TryGetValue(path, out var saved))
            return;
        foreach (var entry in saved)
        {
            // "id" for the project folder, "id\tcwd" for a worktree.
            var tab = entry.IndexOf('\t', StringComparison.Ordinal);
            var id = tab < 0 ? entry : entry[..tab];
            var cwd = tab < 0 ? path : entry[(tab + 1)..];
            if (!Directory.Exists(cwd)) continue;
            var session = new ClaudeSession(OptionsFor(cwd, id));
            p.Sessions.Add(session);
            _sessionsWithSavedId.Add(session);
            LoadSessionHistory(session, Path.Combine(ClaudeSessionStore.ProjectFolder(cwd), id + ".jsonl"));
        }

        p.ActiveSession = p.Sessions.Count > 0 ? 0 : -1;
    }

    private static string SavedSessionEntry(ProjectState p, ClaudeSession s) =>
        PathEquals(s.Options.WorkingDirectory, p.Info.Path) ? s.SessionId! : s.SessionId + "\t" + s.Options.WorkingDirectory;

    private void StopAllSessions()
    {
        foreach (var p in _projects)
            foreach (var s in p.Sessions)
                s.Dispose();
    }

    private void TickSessions()
    {
        var anyChange = false;
        var newId = false;
        foreach (var p in _projects)
        {
            foreach (var s in p.Sessions)
            {
                if (s.DrainChanges() > 0) anyChange = true;
                if (s.SessionId is not null && _sessionsWithSavedId.Add(s)) newId = true;
            }
        }

        if (newId) SaveSettings();
        if (anyChange) RenderProjects();
        RenderSessions(force: false);
    }

    private void SendComposer()
    {
        if (_current is not { } p)
        {
            SetStatus("Pick a project first.", error: true);
            return;
        }

        var input = GetElementById("composer-input");
        var text = input?.Value?.Trim() ?? "";
        if (text.Length == 0) return;
        if (text == "/model" || text.StartsWith("/model ", StringComparison.Ordinal))
        {
            // As in Claude Code: /model opens the picker, /model <name> switches.
            if (input is not null) input.Value = "";
            var name = text[6..].Trim();
            if (name.Length == 0) { _modelMenuOpen = true; RenderModel(); }
            else SetModel(name == "default" ? "" : name);
            return;
        }

        var session = p.Active ?? NewSession(p.Info.Path, null);
        if (session.State == SessionState.Working)
        {
            SetStatus("Claude is still working; stop it first or wait for the turn to end.");
            return;
        }

        session.Send(text);
        if (input is not null) input.Value = "";
        CloseDoc();
        RenderSessions(force: true);
        RenderProjects();
    }

    private void OnPermissionModeChanged(string mode)
    {
        if (mode == _settings.PermissionMode) return;
        if (mode == "bypassPermissions" && !_settings.AllowBypassPermissions)
        {
            SetStatus("Bypass permissions is turned off in Settings.", error: true);
            if (GetElementById("perm-mode") is { } perm) perm.Value = _settings.PermissionMode;
            return;
        }

        _settings.PermissionMode = mode;
        foreach (var s in _current?.Sessions ?? [])
            s.UpdateOptions(s.Options with { PermissionMode = mode });
        SetStatus($"Permission mode: {mode} (applies from the next message)");
    }

    private void OnModelChanged(string model)
    {
        if ((model.Length == 0 ? null : model) == _settings.Model) return;
        _settings.Model = model.Length == 0 ? null : model;
        foreach (var s in _current?.Sessions ?? [])
            s.UpdateOptions(s.Options with { Model = _settings.Model });
        SetStatus($"Model: {(model.Length == 0 ? "default" : model)} (applies from the next message)");
    }

    // ── Rendering ────────────────────────────────────────────────────────────

    private void RenderSessions(bool force, bool scroll = true)
    {
        var p = _current;
        var active = p?.Active;
        RenderSessionTabs(p);

        if (force || active != _renderedSession || active is not null && active.Version != _renderedVersion)
        {
            _renderedSession = active;
            _renderedVersion = active?.Version ?? -1;
            SetRml("transcript", active is null || active.Items.Count == 0 ? EmptySessionRml(p, active) : TranscriptRml(active));
            if (scroll)
                GetElementById("transcript-end")?.Element.ScrollIntoView(false);
        }

        var needs = active is { State: SessionState.NeedsYou, PendingPermissionTools.Count: > 0 };
        SetHidden("permission-bar", !needs);
        if (needs)
        {
            SetRml("permission-bar",
                $"{Markup.Icon("stop", "c-amber")}<div class=\"spacer\" style=\"margin-left: 8dp;\">Claude Code was not allowed to use " +
                $"<span class=\"mono\">{Markup.E(string.Join(", ", active!.PendingPermissionTools))}</span>.</div>" +
                $"<div class=\"btn\" {Markup.Act("dismiss-permission")}>Dismiss</div>" +
                $"<div class=\"btn primary\" {Markup.Act("allow-tools")}>{Markup.Icon("check")}Allow and continue</div>");
        }

        var working = active?.State == SessionState.Working;
        SetRml("send", Markup.Icon(working ? "stop" : "send"));
        GetElementById("send")?.SetClass("danger", working);
        var info = new StringBuilder();
        if (active is not null)
        {
            info.Append(active.Model ?? "default model");
            if (active.TotalCostUsd > 0) info.Append(FormattableString.Invariant($" · ${active.TotalCostUsd:0.00}"));
            if (p is not null && !PathEquals(active.Options.WorkingDirectory, p.Info.Path))
                info.Append(" · ").Append(Path.GetFileName(active.Options.WorkingDirectory));
        }

        SetText("session-info", info.ToString());
        RenderModel();
    }

    private void RenderSessionTabs(ProjectState? p)
    {
        var sb = new StringBuilder();
        if (p is not null)
        {
            for (var i = 0; i < p.Sessions.Count; i++)
            {
                var s = p.Sessions[i];
                var sel = i == p.ActiveSession ? " sel" : "";
                var (dot, state) = s.State switch
                {
                    SessionState.Working => ("working", "working"),
                    SessionState.NeedsYou => ("needs", "needs you"),
                    SessionState.Error => ("needs", "error"),
                    _ => ("", ""),
                };
                var where = PathEquals(s.Options.WorkingDirectory, p.Info.Path) ? "" : $" <span class=\"dim\">({Markup.E(Path.GetFileName(s.Options.WorkingDirectory))})</span>";
                sb.Append($"<div class=\"stab row{sel}\" {Markup.Act("session-select", i.ToString(System.Globalization.CultureInfo.InvariantCulture))}>")
                  .Append($"<div class=\"dot {dot}\"></div><div>{Markup.E(Markup.Trim(s.Title, 28))}{where}</div>")
                  .Append(state.Length > 0 ? $"<div class=\"state\">{state}</div>" : "")
                  .Append($"<div class=\"close\" title=\"Close this session\" {Markup.Act("session-close", i.ToString(System.Globalization.CultureInfo.InvariantCulture))}>{Markup.Icon("x", "ic-sm")}</div></div>");
            }

            sb.Append($"<div class=\"stab row\" title=\"New Claude Code session\" {Markup.Act("session-new")}>{Markup.Icon("plus", "ic-sm")}</div>");
        }

        SetRml("session-tabs", sb.ToString());
    }

    private static string EmptySessionRml(ProjectState? p, ClaudeSession? active)
    {
        if (p is null)
            return "<div class=\"empty\">Pick a project on the left.</div>";
        var sb = new StringBuilder();
        var where = active is null || PathEquals(active.Options.WorkingDirectory, p.Info.Path) ? p.Info.Name : Path.GetFileName(active.Options.WorkingDirectory);
        sb.Append($"<div class=\"empty-title\">{Markup.Icon("claude", "c-amber")} New Claude Code session in <b>{Markup.E(where)}</b>. Type or dictate below.</div>");
        if (p.StoredSessions.Count > 0)
        {
            sb.Append("<div class=\"label\" style=\"margin-top: 18dp;\">RESUME A SESSION</div>");
            foreach (var s in p.StoredSessions.Take(12))
            {
                var open = p.Sessions.Any(x => x.SessionId == s.Id) ? " <span class=\"dim\">(open)</span>" : "";
                sb.Append($"<div class=\"change row\" {Markup.Act("session-resume", s.Id)}>{Markup.Icon("list", "ic-sm")}")
                  .Append($"<div class=\"spacer ellipsis\" style=\"margin-left: 8dp;\">{Markup.E(Markup.Trim(s.Title, 90))}{open}</div>")
                  .Append($"<div class=\"dim small\">{Markup.Ago(s.LastWrite)}</div></div>");
            }
        }

        return sb.ToString();
    }

    private string TranscriptRml(ClaudeSession s)
    {
        var sb = new StringBuilder();
        var items = s.Items;
        var start = Math.Max(0, items.Count - TranscriptMaxItems);
        if (start > 0)
            sb.Append($"<div class=\"msg-result\">{start} earlier items hidden</div>");
        var inTools = false;
        for (var i = start; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Kind == TranscriptKind.Tool)
            {
                if (!inTools) { sb.Append("<div class=\"tools\">"); inTools = true; }
                AppendTool(sb, item);
                continue;
            }

            if (inTools) { sb.Append("</div>"); inTools = false; }
            switch (item.Kind)
            {
                case TranscriptKind.User:
                    sb.Append($"<div class=\"msg-user\">{Markup.E(item.Text)}</div>");
                    break;
                case TranscriptKind.Assistant:
                    sb.Append($"<div class=\"msg-assistant\">{MarkdownToRml.Convert(item.Text)}</div>");
                    break;
                case TranscriptKind.Thinking:
                    sb.Append($"<div class=\"msg-thinking\">{Markup.E(Markup.Trim(item.Text, 400))}</div>");
                    break;
                case TranscriptKind.Plan:
                    sb.Append("<div class=\"plan\"><div class=\"label\">PLAN</div>");
                    foreach (var step in item.PlanItems)
                    {
                        var (cls, mark) = step.Status switch
                        {
                            "completed" => ("done", Markup.Ok),
                            "in_progress" => ("now", Markup.Icon("chevron", "ic-sm c-blue")),
                            _ => ("todo", "<span class=\"dim\">-</span>"),
                        };
                        sb.Append($"<div class=\"{cls}\">{mark} {Markup.E(step.Content)}</div>");
                    }

                    sb.Append("</div>");
                    break;
                case TranscriptKind.Result:
                case TranscriptKind.System:
                    sb.Append($"<div class=\"msg-result\">{Markup.E(item.Text)}</div>");
                    break;
                case TranscriptKind.Error:
                    sb.Append($"<div class=\"msg-error\">{Markup.E(item.Text)}</div>");
                    break;
            }
        }

        if (inTools) sb.Append("</div>");
        if (s.State == SessionState.Working)
            sb.Append("<div class=\"msg-thinking\">Working…</div>");
        sb.Append("<div id=\"transcript-end\"></div>");
        return sb.ToString();
    }

    private static string ToolLine(TranscriptItem item)
    {
        var summary = (item.ToolSummary ?? "").Replace(Home, "~", StringComparison.Ordinal);
        var name = item.ToolName ?? "";
        if (name.Length > 0 && summary.StartsWith(name, StringComparison.Ordinal))
            summary = summary[name.Length..].TrimStart();
        return $"<b>{Markup.E(name)}</b> {Markup.E(Markup.Trim(summary, 140))}";
    }

    private void AppendTool(StringBuilder sb, TranscriptItem item)
    {
        var mark = item.ToolStatus switch { ToolStatus.Ok => Markup.Ok, ToolStatus.Error => Markup.Fail, _ => Markup.Pending };
        var id = item.ToolUseId ?? "";
        sb.Append($"<div class=\"tool row\" {Markup.Act("tool-toggle", id)}><div class=\"st\">{mark}</div>")
          .Append($"<div class=\"ellipsis\">{ToolLine(item)}</div></div>");
        if (id.Length > 0 && _expandedTools.Contains(id) && !string.IsNullOrEmpty(item.ToolOutput))
            sb.Append($"<div class=\"tool-out\">{Markup.E(Markup.Trim(item.ToolOutput, 4000))}</div>");
    }
}
