using System.Text;
using MainframeEngine;
using MainframeEngine.UI.Rml;
using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Codex;
using MainframeHarness.Core.Docs;
using MainframeHarness.Core.Git;
using MainframeHarness.Core.Process;
using MainframeHarness.Core.Settings;
using MainframeHarness.Platform;

namespace MainframeHarness.Ui;

/// <summary>
/// Agent sessions: one tab per <see cref="AgentSession"/> (a <c>claude</c> or <c>codex</c> process), the
/// transcript, the permission bar and the composer. Sessions are Claude Code's own: the empty state lists the ones in
/// its session store for the project, and open tabs are resumed with <c>--resume</c> on the next start.
/// </summary>
internal sealed partial class HarnessUi
{
    private const int TranscriptMaxItems = 250;

    /// <summary>Frames left to pull the transcript back to its end; the scroll only lands once the new layout is in.</summary>
    private int _scrollTranscript;
    private readonly HashSet<string> _expandedTools = new(StringComparer.Ordinal);
    private readonly HashSet<AgentSession> _sessionsWithSavedId = [];
    private AgentSession? _renderedSession;
    private long _renderedVersion = -1;
    private bool _pushToTalk;

    /// <summary>Empty sessions that start in a worktree of their own at the first send (the composer's Worktree box).</summary>
    private readonly HashSet<AgentSession> _worktreeWanted = [];

    /// <summary>Sessions whose worktree is being created; their first message waits for it.</summary>
    private readonly HashSet<AgentSession> _worktreeCreating = [];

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
            _worktreeWanted.Remove(s);
            RemoveSessionWorktree(p, s.Options.WorkingDirectory);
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
            if (p.Active is { } a && a.Items.Count == 0 && a.SessionId is null && !_worktreeCreating.Contains(a))
            {
                a.Dispose();
                p.Sessions.RemoveAt(p.ActiveSession);
                _worktreeWanted.Remove(a);
            }

            var session = NewSession(p.Info.Path, arg);
            if (stored is not null)
                LoadSessionHistory(session, stored.Path);
        });
        on("worktree-toggle", _ =>
        {
            if (_current is not { } p) return;
            var s = p.Active ?? NewSession(p.Info.Path, null);
            if (!CanPickWorktree(p, s)) return;
            if (!_worktreeWanted.Remove(s)) _worktreeWanted.Add(s);
            RenderSessions(force: true);
        });
        on("send", _ =>
        {
            if (_current?.Active is { InTurn: true } s) s.Interrupt();
            else SendComposer();
        });
        on("allow-tools", _ =>
        {
            if (_current?.Active is ClaudeSession s && s.PendingPermissionTools.Count > 0)
            {
                s.AllowAndRetry(s.PendingPermissionTools);
                RenderSessions(force: true);
            }
        });
        on("dismiss-permission", _ => SetHidden("permission-bar", true));
        on("perm-allow", arg => AnswerPermission(arg, allow: true, always: false));
        on("perm-always", arg => AnswerPermission(arg, allow: true, always: true));
        on("perm-deny", arg => AnswerPermission(arg, allow: false, always: false));
        on("ask-pick", PickAnswer);
        on("ask-send", arg => SendAnswers(arg));
        on("select-text", _ => ShowSelectText(!_selectText));
        on("slash-pick", arg =>
        {
            if (arg is null || GetElementById("composer-input") is not { } input) return;
            input.Value = "/" + arg + " ";
            input.Focus();
            _slash = [];
            _slashPick = 0;
            SetHidden("slash-menu", true);
        });
        on("lightbox", arg =>
        {
            if (arg is null) return;
            // Every picture the session was sent, so the arrows walk the whole conversation, not one message.
            _shots = _current?.Active is { } s
                ? s.Items.Where(i => i.Kind == TranscriptKind.User).SelectMany(i => MessageImages.From(i.Text))
                    .Distinct(StringComparer.Ordinal).ToList()
                : [];
            if (!_shots.Contains(arg, StringComparer.Ordinal))
                _shots = [arg];
            _shot = Math.Max(0, _shots.IndexOf(arg));
            RenderLightbox();
        });
        on("lightbox-next", _ => StepShot(1));
        on("lightbox-prev", _ => StepShot(-1));
        on("lightbox-close", _ => { _shots = []; RenderLightbox(); });
        on("answer", arg =>
        {
            if (arg is null) return;
            if (GetElementById("composer-input") is { } input)
                input.Value = input.Value is { Length: > 0 } typed ? typed.TrimEnd() + "\n" + arg : arg;
            SendComposer();
        });
        on("requeue", arg =>
        {
            if (_current?.Active is not { } s || !int.TryParse(arg, out var i) || i >= s.Queued.Count) return;
            var text = s.Queued[i];
            s.Unqueue(i);
            if (GetElementById("composer-input") is { } input)
                input.Value = input.Value is { Length: > 0 } typed ? typed.TrimEnd() + "\n" + text : text;
            RenderSessions(force: false);
        });
        on("unqueue", arg =>
        {
            if (_current?.Active is { } s && int.TryParse(arg, out var i))
            {
                s.Unqueue(i);
                RenderSessions(force: false);
            }
        });
        on("att-remove", arg =>
        {
            if (_current is { } p && int.TryParse(arg, out var i) && i >= 0 && i < p.Attachments.Count)
            {
                p.Attachments.RemoveAt(i);
                RenderAttachments();
            }
        });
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
        AppendSystemPrompt = _settings.GenerativeUi ? OpenUiSystemPrompt : null,
    };

    private static CodexSessionOptions CodexOptionsFor(string cwd, string? resumeId, string mode) => new()
    {
        WorkingDirectory = cwd,
        PermissionMode = mode,
        ResumeSessionId = resumeId,
        CodexPath = ToolPath.Resolve("codex"),
    };

    /// <summary>The agent of a session can still be picked: nothing sent, nothing resumed.</summary>
    private bool CanPickAgent(AgentSession s) => s.Items.Count == 0 && s.SessionId is null && !_worktreeCreating.Contains(s);

    /// <summary>Puts an empty session of the other agent in the active tab's place; its folder and Worktree box stay.</summary>
    private void ReplaceActive(ProjectState p, AgentSession replacement)
    {
        var old = p.Active!;
        p.Sessions[p.ActiveSession] = replacement;
        if (_worktreeWanted.Remove(old)) _worktreeWanted.Add(replacement);
        old.Dispose();
    }

    /// <summary>Opens a new session tab in the current project, working in <paramref name="cwd"/> (the project or one of its worktrees).</summary>
    private AgentSession NewSession(string cwd, string? resumeId)
    {
        var p = _current!;
        // With another session already working in the main checkout, a new one gets a worktree unless unticked.
        var isolate = resumeId is null && PathEquals(cwd, p.Info.Path) && p.IsGit
            && p.Sessions.Any(s => PathEquals(s.Options.WorkingDirectory, p.Info.Path));
        var session = new ClaudeSession(OptionsFor(cwd, resumeId));
        p.Sessions.Add(session);
        if (isolate) _worktreeWanted.Add(session);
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

    private void LoadSessionHistory(AgentSession session, string transcriptPath) =>
        _ui.Run(() => Task.Run(() => ClaudeSessionStore.LoadTranscript(transcriptPath)), items =>
        {
            if (session.Items.Count == 0)
                session.LoadHistory(items);
            RenderSessions(force: true);
        });

    private void LoadCodexHistory(AgentSession session, string threadId) =>
        _ui.Run(() => CodexClient.TranscriptAsync(ToolPath.Resolve("codex"), threadId), items =>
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
            var (id, folder, codex) = SavedTab.Parse(entry);
            var cwd = folder ?? path;
            if (!Directory.Exists(cwd)) continue;
            AgentSession session = codex ? new CodexSession(CodexOptionsFor(cwd, id, _settings.PermissionMode)) : new ClaudeSession(OptionsFor(cwd, id));
            p.Sessions.Add(session);
            _sessionsWithSavedId.Add(session);
            if (codex)
                LoadCodexHistory(session, id);
            else
                LoadSessionHistory(session, Path.Combine(ClaudeSessionStore.ProjectFolder(cwd), id + ".jsonl"));
        }

        p.ActiveSession = p.Sessions.Count > 0 ? 0 : -1;
    }

    private static string SavedSessionEntry(ProjectState p, AgentSession s) =>
        new SavedTab(s.SessionId!, PathEquals(s.Options.WorkingDirectory, p.Info.Path) ? null : s.Options.WorkingDirectory, s is CodexSession).ToString();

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

    /// <summary>
    /// Files dragged from Finder onto the window go into the composer as absolute paths, the way a path dropped on a
    /// terminal does: Claude Code reads them from there, images included.
    /// </summary>
    private void OnFilesDropped(FilesDroppedEvent e)
    {
        if (_current is null)
        {
            SetStatus("Pick a project first.", error: true);
            return;
        }

        if (_gitViewOpen)
        {
            _gitViewOpen = false;
            ApplyViewState();
        }

        foreach (var path in e.Paths)
            AddAttachment(path);
        SetStatus(e.Paths.Count == 1 ? $"Attached {Path.GetFileName(e.Paths[0])}." : $"Attached {e.Paths.Count} files.");
    }

    /// <summary>
    /// Paste with an image on the clipboard (a screenshot, a copied picture): the image is written to a PNG in the
    /// temporary folder and its path appended, so pasting into the composer works like dropping the file. False means
    /// the clipboard holds no image and Paste belongs to the focused field.
    /// </summary>
    private bool PasteImageIntoComposer()
    {
        if (Parent is not UiLayer { Context: { } context } || context.FocusElement is not { IsNull: false } focus || focus.Id != "composer-input")
            return false;
        if (MacNative.ClipboardImagePng() is not { Length: > 0 } png)
            return false;

        var path = Path.Combine(Path.GetTempPath(), $"harness-paste-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
        try
        {
            File.WriteAllBytes(path, png);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Could not save the pasted image: {ex.Message}", error: true);
            return true;
        }

        AddAttachment(path);
        SetStatus($"Attached the pasted image as {Path.GetFileName(path)}.");
        return true;
    }

    /// <summary>Attaches a file to the next message: a thumbnail above the composer, its path sent with the text.</summary>
    private void AddAttachment(string path)
    {
        if (_current is not { } p || p.Attachments.Contains(path, StringComparer.Ordinal)) return;
        p.Attachments.Add(path);
        RenderAttachments();
        GetElementById("composer-input")?.Focus();
    }

    /// <summary>True while the transcript is parked at its end (or too short to scroll): then it follows new output.</summary>
    private bool TranscriptAtBottom()
    {
        if (GetElementById("transcript-wrap") is not { } wrap || GetElementById("transcript-end") is not { } end)
            return true;
        var view = wrap.Bounds;
        var marker = end.Bounds;
        // Within a line of the bottom edge counts as parked: the marker sits just under the last message.
        return view.Height <= 0 || marker.Y <= view.Y + view.Height + 24;
    }

    /// <summary>
    /// Replacing the transcript's RML puts RmlUi's scroll back at the top, and the scroll back to the end only lands
    /// once the new content has been laid out. Streaming output redraws several times a second, so each of those
    /// frames showed the top for an instant: the jitter while Claude types. Laying out here, inside the same frame,
    /// means the end is in view when the frame is drawn. <paramref name="sameFrame"/> is off while an RmlUi event is
    /// being handled (a click): updating the context from inside a listener is not worth the risk for a one-off jump.
    /// </summary>
    private void ScrollToEnd(bool sameFrame)
    {
        if (sameFrame && Parent is UiLayer { Context: { } context })
            context.Update();
        GetElementById("transcript-end")?.Element.ScrollIntoView(false);
        _scrollTranscript = sameFrame ? 1 : 2;
    }

    /// <summary>Runs after the frame's layout, so the end marker is where the new content put it.</summary>
    private void TickTranscriptScroll()
    {
        if (_scrollTranscript <= 0)
            return;
        _scrollTranscript--;
        GetElementById("transcript-end")?.Element.ScrollIntoView(false);
    }

    /// <summary>The attached files above the composer: images as thumbnails, anything else as a named chip.</summary>
    /// <summary>
    /// Buttons for the answers the last message offers, so a question can be clicked rather than typed. The -p CLI has
    /// no tool for asking one, so the options are read out of the message itself (see <see cref="AnswerOptions"/>).
    /// </summary>
    private bool _selectText;
    private long _selectTextVersion = -1;

    /// <summary>
    /// The copy view: RmlUi can only select text inside a text box, so Select text swaps the transcript for one
    /// holding the same conversation as plain text. It is a snapshot; sending a message closes it.
    /// </summary>
    private void ShowSelectText(bool show)
    {
        _selectText = show && _current?.Active is { Items.Count: > 0 };
        _selectTextVersion = -1;
        RenderSelectText(_current?.Active);
        ApplyViewState();
        if (_selectText)
            GetElementById("transcript-text")?.Focus();
        RenderSessionTabs(_current);
    }

    /// <summary>Keeps the copy view on the conversation; only a changed turn rewrites it, which drops the selection.</summary>
    private void RenderSelectText(AgentSession? active)
    {
        if (!_selectText || active is null || active.Version == _selectTextVersion)
            return;
        _selectTextVersion = active.Version;
        if (GetElementById("transcript-text") is { } box)
            box.Value = TranscriptText.Plain(active.Items);
    }

    private List<string> _slash = [];
    private int _slashPick;

    /// <summary>
    /// The "/" menu: the skills this project's CLI reported, filtered by what has been typed. Claude Code names its
    /// skills in system/init, so the list is kept in settings for the menu to work before a session has started.
    /// </summary>
    private void RenderSlashMenu()
    {
        var typed = GetElementById("composer-input")?.Value ?? "";
        _slash = Commands(typed);
        SetHidden("slash-menu", _slash.Count == 0);
        if (_slash.Count == 0)
            return;
        _slashPick = Math.Clamp(_slashPick, 0, _slash.Count - 1);
        var sb = new StringBuilder();
        for (var i = 0; i < _slash.Count; i++)
            sb.Append($"<div class=\"row{(i == _slashPick ? " sel" : "")}\" {Markup.Act("slash-pick", _slash[i])}>")
              .Append($"<div class=\"cmd mono\">/{Markup.E(_slash[i])}</div></div>");
        SetRml("slash-menu", sb.ToString());
    }

    /// <summary>Matches for a line that is still only a command: "/" and a name, with no argument typed yet.</summary>
    private List<string> Commands(string typed)
    {
        if (!typed.StartsWith('/') || typed.Contains(' ', StringComparison.Ordinal) || typed.Contains('\n', StringComparison.Ordinal))
            return [];
        if (_current?.Active is CodexSession)
            return []; // the skills are Claude Code's
        var prefix = typed[1..];
        var all = _current?.Active?.Context?.Skills is { Count: > 0 } live ? live : _settings.Skills;
        return [.. all.Where(n => n.Contains(prefix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? 0 : 1, Comparer<int>.Default)
            .ThenBy(n => n, StringComparer.OrdinalIgnoreCase).Take(8)];
    }

    /// <summary>Moves the highlight, or completes it. True when the menu took the key.</summary>
    private bool OnSlashKey(RmlKey key)
    {
        if (_slash.Count == 0)
            return false;
        switch (key)
        {
            case RmlKey.Down: _slashPick = (_slashPick + 1) % _slash.Count; RenderSlashMenu(); return true;
            case RmlKey.Up: _slashPick = (_slashPick + _slash.Count - 1) % _slash.Count; RenderSlashMenu(); return true;
            case RmlKey.Tab or RmlKey.Return or RmlKey.NumpadEnter: _actions["slash-pick"](_slash[_slashPick]); return true;
            case RmlKey.Escape: _slash = []; SetHidden("slash-menu", true); return true;
            default: return false;
        }
    }

    private AgentSession? _answersSession;
    private long _answersVersion = -1;

    private void RenderAnswers(AgentSession? session)
    {
        if (session == _answersSession && session?.Version == _answersVersion)
            return;
        _answersSession = session;
        _answersVersion = session?.Version ?? -1;

        var last = session is { State: SessionState.Idle } s ? s.Items.LastOrDefault(i => i.Kind != TranscriptKind.Result) : null;
        // A reply that carries its own buttons (an OpenUI block that answers) needs no guessed ones under it.
        var options = last is { Kind: TranscriptKind.Assistant } && !(_settings.GenerativeUi && last.Text.Contains("@ToAssistant", StringComparison.Ordinal))
            ? AnswerOptions.From(last.Text) : [];
        SetHidden("answer-bar", options.Count == 0);
        if (options.Count == 0)
            return;
        var sb = new StringBuilder($"<div class=\"dim small\" style=\"margin-right: 4dp;\">Answer:</div>");
        foreach (var option in options)
            sb.Append($"<div class=\"btn\" title=\"{Markup.E(option)}\" {Markup.Act("answer", option)}>{Markup.E(Markup.Trim(option, 42))}</div>");
        SetRml("answer-bar", sb.ToString());
    }

    /// <summary>Messages typed mid-turn, waiting above the composer until the turn ends.</summary>
    private void RenderQueued(AgentSession? session)
    {
        var queued = session?.Queued ?? [];
        SetHidden("composer-queue", queued.Count == 0);
        var held = session?.QueueHeld == true;
        var sb = new StringBuilder();
        for (var i = 0; i < queued.Count; i++)
        {
            var index = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var title = held
                ? "Not sent: the turn ended needing you. Click to put it back in the composer."
                : queued[i];
            sb.Append($"<div class=\"att{(held ? " held" : "")}\" title=\"{Markup.E(title)}\" {Markup.Act("requeue", index)}>")
              .Append($"<div class=\"name\">{Markup.Icon(held ? "stop" : "send", "ic-sm")}")
              .Append($"{Markup.E(Markup.Trim(queued[i].Split('\n', 2)[0], 60))}</div>")
              .Append($"<div class=\"x\" title=\"Drop this message\" {Markup.Act("unqueue", index)}>{Markup.Icon("x", "ic-sm")}</div></div>");
        }

        SetRml("composer-queue", sb.ToString());
    }

    private void RenderAttachments()
    {
        var files = _current?.Attachments ?? [];
        SetHidden("composer-files", files.Count == 0);
        var sb = new StringBuilder();
        for (var i = 0; i < files.Count; i++)
        {
            var path = files[i];
            // RmlUi loads an absolute path through the same file interface as the document's own images.
            var body = IsImage(path)
                ? $"<img class=\"thumb\" src=\"{Markup.E(path)}\"/>"
                : $"<div class=\"name\">{Markup.Icon("file")}{Markup.E(Path.GetFileName(path))}</div>";
            sb.Append($"<div class=\"att\" title=\"{Markup.E(path)}\">{body}")
              .Append($"<div class=\"x\" title=\"Remove\" {Markup.Act("att-remove", i.ToString(System.Globalization.CultureInfo.InvariantCulture))}>{Markup.Icon("x", "ic-sm")}</div></div>");
        }

        SetRml("composer-files", sb.ToString());
    }

    /// <summary>What the engine's image loader draws (stb plus SVG); anything else gets a named chip.</summary>
    private static bool IsImage(string path) => MessageImages.IsImage(path);

    private void AnswerPermission(string? requestId, bool allow, bool always)
    {
        if (requestId is null || _current?.Active is not { } s)
            return;
        s.AnswerPermission(requestId, allow, always);
        RenderSessions(force: true);
    }

    // AskUserQuestion: the picks so far for the request on screen, by question index.
    private string? _picksFor;
    private readonly Dictionary<int, List<int>> _picks = [];

    private string QuestionsRml(string requestId, IReadOnlyList<UserQuestion> questions)
    {
        if (_picksFor != requestId)
        {
            _picksFor = requestId;
            _picks.Clear();
        }

        var sb = new StringBuilder("<div class=\"col spacer ask\">");
        for (var q = 0; q < questions.Count; q++)
        {
            var question = questions[q];
            sb.Append("<div class=\"ask-q\">");
            if (question.Header is { Length: > 0 } header)
                sb.Append($"<span class=\"chip\">{Markup.E(header)}</span> ");
            sb.Append(Markup.E(question.Question)).Append(question.MultiSelect ? " <span class=\"dim\">(pick any)</span>" : "")
              .Append("</div><div class=\"row ask-opts\">");
            for (var o = 0; o < question.Options.Count; o++)
            {
                var option = question.Options[o];
                var picked = _picks.TryGetValue(q, out var list) && list.Contains(o) ? " primary" : "";
                var title = option.Description is { Length: > 0 } d ? $" title=\"{Markup.E(d)}\"" : "";
                sb.Append($"<div class=\"btn{picked}\"{title} {Markup.Act("ask-pick", FormattableString.Invariant($"{requestId}|{q}|{o}"))}>{Markup.E(option.Label)}</div>");
            }

            sb.Append("</div>");
        }

        sb.Append("</div>")
          .Append($"<div class=\"btn\" title=\"Don't answer: Claude goes on without it\" {Markup.Act("perm-deny", requestId)}>Skip</div>");
        if (NeedsSendButton(questions))
            sb.Append($"<div class=\"btn primary\" title=\"Send the answers\" {Markup.Act("ask-send", requestId)}>{Markup.Icon("send")}Send</div>");
        return sb.ToString();
    }

    // One click answers a lone single-choice question; several questions, or a pick-any one, wait for Send.
    private static bool NeedsSendButton(IReadOnlyList<UserQuestion> questions) => questions.Count > 1 || questions[0].MultiSelect;

    private void PickAnswer(string? arg)
    {
        if (arg?.Split('|') is not [var requestId, var qs, var os] || !int.TryParse(qs, out var q) || !int.TryParse(os, out var o)
            || _current?.Active?.PendingPermissions.FirstOrDefault(r => r.RequestId == requestId) is not { } request
            || UserQuestions.From(request) is not { Count: > 0 } questions || q >= questions.Count || o >= questions[q].Options.Count)
            return;
        if (_picksFor != requestId)
        {
            _picksFor = requestId;
            _picks.Clear();
        }

        var list = _picks.TryGetValue(q, out var l) ? l : _picks[q] = [];
        if (!questions[q].MultiSelect)
            list.Clear();
        if (!list.Remove(o))
            list.Add(o);
        if (NeedsSendButton(questions))
            RenderSessions(force: true);
        else
            SendAnswers(requestId);
    }

    private void SendAnswers(string? requestId)
    {
        if (requestId is null || _current?.Active is not ClaudeSession s
            || s.PendingPermissions.FirstOrDefault(r => r.RequestId == requestId) is not { } request
            || UserQuestions.From(request) is not { Count: > 0 } questions)
            return;
        var answers = new Dictionary<string, string>();
        for (var q = 0; q < questions.Count; q++)
        {
            if (_picksFor == requestId && _picks.TryGetValue(q, out var picked) && picked.Count > 0)
                answers[questions[q].Question] = string.Join(", ", picked.Order().Select(o => questions[q].Options[o].Label));
        }

        if (answers.Count == 0)
            return; // nothing picked yet: Skip is the way to send no answer
        s.AnswerQuestions(requestId, answers);
        _picks.Clear();
        RenderSessions(force: true);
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
        if (text.Length == 0 && p.Attachments.Count == 0) return;
        if (text == "/model" || text.StartsWith("/model ", StringComparison.Ordinal))
        {
            // As in Claude Code: /model opens the picker, /model <name> switches.
            if (input is not null) input.Value = "";
            var name = text[6..].Trim();
            if (name.Length == 0) { _modelMenuOpen = true; RenderModel(); }
            else if (_current?.Active is CodexSession) SetCodexModel(name);
            else SetModel(name == "default" ? "" : name);
            return;
        }

        var session = p.Active ?? NewSession(p.Info.Path, null);
        if (_worktreeCreating.Contains(session)) return;
        var message = WithAttachments(text, p);
        if (_worktreeWanted.Remove(session))
            SendInNewWorktree(p, session, message);
        else
        {
            var queuing = session.InTurn;
            session.Send(message);
            if (queuing)
                SetStatus("Queued: it sends when this turn ends.");
        }

        p.Attachments.Clear();
        _slash = [];
        _slashPick = 0;
        SetHidden("slash-menu", true);
        RenderAttachments();
        if (input is not null) input.Value = "";
        CloseDoc();
        RenderSessions(force: true);
        RenderProjects();
    }

    /// <summary>
    /// The first message of a session whose Worktree box is ticked: creates <c>.claude/worktrees/&lt;name&gt;</c> on
    /// <c>claude/&lt;name&gt;</c>, then starts Claude Code there. When git fails the message goes back to the composer and
    /// nothing starts.
    /// </summary>
    private void SendInNewWorktree(ProjectState p, AgentSession session, string message)
    {
        _worktreeCreating.Add(session);
        SetStatus("Creating a worktree...");
        var random = new Random(GameRandom.Next());
        _ui.Run(() => SessionWorktrees.CreateAsync(p.Info.Path, random), result =>
        {
            _worktreeCreating.Remove(session);
            if (!p.Sessions.Contains(session))
            {
                // Closed while git worked: the new worktree holds nothing yet.
                if (result.Path is { } orphan) RemoveSessionWorktree(p, orphan);
                return;
            }

            if (result.Path is not { } path)
            {
                _worktreeWanted.Add(session);
                SetStatus("Could not create a worktree: " + result.Error, error: true);
                if (p == _current && p.Active == session && GetElementById("composer-input") is { } input)
                    input.Value = input.Value is { Length: > 0 } typed ? message + "\n" + typed : message;
                RenderSessions(force: true);
                return;
            }

            session.UpdateOptions(session.Options with { WorkingDirectory = path });
            session.Send(message);
            SetStatus($"Working in {SessionWorktrees.BranchFor(Path.GetFileName(path))}.");
            SaveSettings();
            RenderSessions(force: true);
            RenderProjects();
        });
        RenderSessions(force: true);
    }

    /// <summary>
    /// After a session in a worktree of its own closes, removes the worktree and its branch when that loses nothing and
    /// no other tab works there; otherwise says why it stays.
    /// </summary>
    private void RemoveSessionWorktree(ProjectState p, string cwd)
    {
        if (!SessionWorktrees.IsSessionWorktree(p.Info.Path, cwd)
            || _projects.Any(o => o.Sessions.Any(s => PathEquals(s.Options.WorkingDirectory, cwd))))
            return;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(cwd));
        _ui.Run(() => SessionWorktrees.RemoveIfEmptyAsync(p.Info.Path, cwd), kept =>
        {
            SetStatus(kept is null ? $"Removed worktree {name}: nothing in it to keep." : $"Kept worktree {name}: {kept}.");
            p.StatusTime = default;
            RenderProjects();
        });
    }

    /// <summary>An empty session in the main checkout of a Git project can still choose to start in a worktree.</summary>
    private bool CanPickWorktree(ProjectState p, AgentSession s) =>
        s.Items.Count == 0 && s.SessionId is null && !_worktreeCreating.Contains(s)
        && PathEquals(s.Options.WorkingDirectory, p.Info.Path) && p.IsGit;

    /// <summary>The composer's Worktree box while the session can still choose.</summary>
    private void RenderWorktreeOption(ProjectState? p, AgentSession? active)
    {
        var show = p is not null && (active is null ? p.IsGit : CanPickWorktree(p, active) || _worktreeCreating.Contains(active));
        SetHidden("worktree-opt", !show);
        if (!show) return;
        var on = active is not null && (_worktreeWanted.Contains(active) || _worktreeCreating.Contains(active));
        SetRml("worktree-opt",
            $"<div class=\"wt-opt row\" title=\"Work in a git worktree of its own (.claude/worktrees, branch claude/...), made at the first message\" {Markup.Act("worktree-toggle")}>" +
            $"<div class=\"cbox{(on ? " on" : "")}\">{(on ? Markup.Icon("check", "ic-sm") : "")}</div><div>Worktree</div></div>");
    }

    /// <summary>The attached files go to Claude as absolute paths on their own lines; it reads them from there.</summary>
    private static string WithAttachments(string text, ProjectState p)
    {
        if (p.Attachments.Count == 0) return text;
        var sb = new StringBuilder(text);
        foreach (var path in p.Attachments)
            sb.Append(sb.Length == 0 ? "" : "\n").Append(path.Contains(' ', StringComparison.Ordinal) ? $"\"{path}\"" : path);
        return sb.ToString();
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
        foreach (var s in (_current?.Sessions ?? []).OfType<ClaudeSession>())
            s.UpdateOptions(s.Options with { Model = _settings.Model });
        SetStatus($"Model: {(model.Length == 0 ? "default" : model)} (applies from the next message)");
    }

    // ── Rendering ────────────────────────────────────────────────────────────

    private void RenderSessions(bool force, bool scroll = true)
    {
        var p = _current;
        var active = p?.Active;
        RenderSessionTabs(p);
        RenderAttachments();
        RenderQueued(active);
        RenderSelectText(active);
        RenderSessionPanel();

        // Replacing the transcript's RML puts RmlUi's scroll back at the top, so a reader who scrolled up is left
        // alone: new output waits until they come back to the end. Anything the reader asked for (force) renders now.
        // _scrollTranscript > 0 means the last render's jump to the end has not landed yet: the position measured
        // then is the top RmlUi reset to, not where the reader put it.
        var holding = _scrollTranscript == 0 && !force && scroll && active == _renderedSession && !TranscriptAtBottom();
        // The working line sits under the transcript, in elements of its own: its clock changes every second without
        // replacing the transcript, and the robot's RML is set once per turn, so its animations are not restarted.
        // Empty when idle: an animated element, even a hidden one, keeps the render-on-demand loop drawing.
        var typing = active is { State: SessionState.Working };
        SetHidden("working", !typing && _robotDemo is null);
        if (typing)
        {
            var (mode, verb, tool) = Activity(active!);
            SetRml("robot", RobotRml(mode));
            SetRml("working-text", WorkingLine(active!, verb, tool));
        }
        else
        {
            SetRml("robot", _robotDemo is null ? "" : RobotRml(_robotDemo));
            SetRml("working-text", _robotDemo is null ? "" : RobotWord(_robotDemo) + Clock(11_000)); // a sample clock, as a turn shows
        }
        if (!holding && (force || active != _renderedSession || active is not null && active.Version != _renderedVersion))
        {
            _renderedSession = active;
            _renderedVersion = active?.Version ?? -1;
            _words.Clear();
            SetRml("transcript", active is null || active.Items.Count == 0 ? EmptySessionRml(p, active) : TranscriptRml(active));
            IndexWords();
            if (scroll)
                ScrollToEnd(sameFrame: !force);
        }

        var ask = active?.PendingPermissions.FirstOrDefault();
        var needs = ask is not null || active is { State: SessionState.NeedsYou, PendingPermissionTools.Count: > 0 };
        SetHidden("permission-bar", !needs);
        if (ask is not null && UserQuestions.From(ask) is { Count: > 0 } questions)
            SetRml("permission-bar", QuestionsRml(ask.RequestId, questions));
        else if (ask is not null)
        {
            var more = active!.PendingPermissions.Count > 1 ? $" (+{active.PendingPermissions.Count - 1} more)" : "";
            SetRml("permission-bar",
                $"{Markup.Icon("stop", "c-amber")}<div class=\"spacer\" style=\"margin-left: 8dp;\">Allow " +
                $"<span class=\"mono\">{Markup.E(ToolSummaries.Describe(ask.ToolName, ask.Input))}</span>?{more}</div>" +
                $"<div class=\"btn\" title=\"Deny this call\" {Markup.Act("perm-deny", ask.RequestId)}>Deny</div>" +
                (ask.CanAlwaysAllow
                    ? $"<div class=\"btn\" title=\"Allow, and stop asking for this in this session\" {Markup.Act("perm-always", ask.RequestId)}>Always</div>"
                    : "") +
                $"<div class=\"btn primary\" title=\"Allow this call\" {Markup.Act("perm-allow", ask.RequestId)}>{Markup.Icon("check")}Allow</div>");
        }
        else if (needs)
        {
            SetRml("permission-bar",
                $"{Markup.Icon("stop", "c-amber")}<div class=\"spacer\" style=\"margin-left: 8dp;\">Claude Code was not allowed to use " +
                $"<span class=\"mono\">{Markup.E(string.Join(", ", active!.PendingPermissionTools))}</span>.</div>" +
                $"<div class=\"btn\" {Markup.Act("dismiss-permission")}>Dismiss</div>" +
                $"<div class=\"btn primary\" {Markup.Act("allow-tools")}>{Markup.Icon("check")}Allow and continue</div>");
        }

        // The CLI names its skills once a session starts; keep them for the "/" menu to use next time.
        if (active?.Context?.Skills is { Count: > 0 } skills && !skills.SequenceEqual(_settings.Skills))
        {
            _settings.Skills = [.. skills];
            SaveSettings();
        }

        RenderAnswers(active);
        var working = active?.InTurn == true;
        SetRml("send", Markup.Icon(working ? "stop" : "send"));
        GetElementById("send")?.SetClass("danger", working);
        var info = new StringBuilder();
        if (active is not null)
        {
            info.Append(active is CodexSession ? CodexModelName(active) : active.Model ?? "default model");
            if (active.TotalCostUsd > 0) info.Append(FormattableString.Invariant($" · ${active.TotalCostUsd:0.00}"));
            if (p is not null && !PathEquals(active.Options.WorkingDirectory, p.Info.Path))
            {
                var folder = Path.GetFileName(active.Options.WorkingDirectory);
                info.Append(" · ").Append(SessionWorktrees.IsSessionWorktree(p.Info.Path, active.Options.WorkingDirectory) ? SessionWorktrees.BranchFor(folder) : folder);
            }
        }

        SetText("session-info", info.ToString());
        RenderWorktreeOption(p, active);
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
                var agent = s is CodexSession ? " <span class=\"dim\">ChatGPT</span>" : "";
                var where = PathEquals(s.Options.WorkingDirectory, p.Info.Path) ? "" : $" <span class=\"dim\">({Markup.E(Path.GetFileName(s.Options.WorkingDirectory))})</span>";
                sb.Append($"<div class=\"stab row{sel}\" {Markup.Act("session-select", i.ToString(System.Globalization.CultureInfo.InvariantCulture))}>")
                  .Append($"<div class=\"dot {dot}\"></div><div>{Markup.E(Markup.Trim(s.Title, 28))}{agent}{where}</div>")
                  .Append(state.Length > 0 ? $"<div class=\"state\">{state}</div>" : "")
                  .Append($"<div class=\"close\" title=\"Close this session\" {Markup.Act("session-close", i.ToString(System.Globalization.CultureInfo.InvariantCulture))}>{Markup.Icon("x", "ic-sm")}</div></div>");
            }

            sb.Append($"<div class=\"stab row\" title=\"New session\" {Markup.Act("session-new")}>{Markup.Icon("plus", "ic-sm")}</div>");
            if (p.Active is { Items.Count: > 0 })
                sb.Append("<div class=\"spacer\"></div>")
                  .Append($"<div class=\"stab row{(_selectText ? " sel" : "")}\" title=\"This conversation as plain text to select and copy (Shift+Cmd+C)\" {Markup.Act("select-text")}><div>{(_selectText ? "Done" : "Select text")}</div></div>");
        }

        SetRml("session-tabs", sb.ToString());
    }

    private static string EmptySessionRml(ProjectState? p, AgentSession? active)
    {
        if (p is null)
            return "<div class=\"empty\">Pick a project on the left.</div>";
        var sb = new StringBuilder();
        var where = active is null || PathEquals(active.Options.WorkingDirectory, p.Info.Path) ? p.Info.Name : Path.GetFileName(active.Options.WorkingDirectory);
        sb.Append($"<div class=\"empty-title\">{(active is CodexSession ? Markup.Icon("terminal", "c-green") + " New ChatGPT" : Markup.Icon("claude", "c-amber") + " New Claude Code")} session in <b>{Markup.E(where)}</b>. Type or dictate below.</div>");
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

    private string TranscriptRml(AgentSession s)
    {
        var sb = new StringBuilder();
        _words.Clear();
        var items = s.Items;
        var start = Math.Max(0, items.Count - TranscriptMaxItems);
        if (start > 0)
            sb.Append($"<div class=\"msg-result\">{start} earlier items hidden</div>");
        var inTools = false;
        var live = LiveFrom(s);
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
                    sb.Append($"<div class=\"msg-user\">{SelectableRml.Wrap(MarkdownToRml.Convert(item.Text), _words)}");
                    AppendShots(sb, MessageImages.From(item.Text));
                    sb.Append("</div>");
                    break;
                case TranscriptKind.Assistant:
                    sb.Append("<div class=\"msg-assistant\">");
                    AppendAssistant(sb, s, i, item.Text, i >= live);
                    sb.Append("</div>");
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
                    sb.Append($"<div class=\"msg-result\">{SelectableRml.Wrap(Markup.E(item.Text), _words)}</div>");
                    break;
                case TranscriptKind.Error:
                    sb.Append($"<div class=\"msg-error\">{SelectableRml.Wrap(Markup.E(item.Text), _words)}</div>");
                    if (AuthError.NeedsLogin(s.Items, i) && s is CodexSession)
                        sb.Append($"<div class=\"msg-login\"><div class=\"btn primary\" data-action=\"codex-login\" title=\"Runs {AuthError.CodexLoginCommand} in the Terminal tab\">{Markup.Icon("terminal", "ic-sm")}Log in</div></div>");
                    else if (AuthError.NeedsLogin(s.Items, i))
                        sb.Append($"<div class=\"msg-login\"><div class=\"btn primary\" data-action=\"claude-login\" title=\"Runs {AuthError.LoginCommand} in the Terminal tab\">{Markup.Icon("claude", "ic-sm")}Log in</div></div>");
                    break;
            }
        }

        if (inTools) sb.Append("</div>");
        return sb.ToString();
    }

    /// <summary>A tool call's argument without its name: "Bash  just test" becomes "just test".</summary>
    private static string ToolArg(TranscriptItem item)
    {
        var summary = (item.ToolSummary ?? "").Replace(Home, "~", StringComparison.Ordinal);
        var name = item.ToolName ?? "";
        return name.Length > 0 && summary.StartsWith(name, StringComparison.Ordinal) ? summary[name.Length..].TrimStart() : summary;
    }

    /// <summary>The robot's mode forced by <c>--action robot:&lt;mode&gt;</c>, so a screenshot can show one without a turn.</summary>
    private string? _robotDemo;

    /// <summary>
    /// The robot at its desk beside the working line: plain boxes placed and animated by harness.rcss (#robot), since
    /// RmlUi cannot animate the parts of an SVG. Every mode's props are here; the mode class shows and moves its own.
    /// </summary>
    private static string RobotRml(string mode) =>
        $"<div class=\"bot {mode}\">" +
        "<div class=\"desk\"></div><div class=\"leg l1\"></div><div class=\"leg l2\"></div>" +
        "<div class=\"crt\"></div><div class=\"screen\"></div><div class=\"stand\"></div>" +
        "<div class=\"code c1\"></div><div class=\"code c2\"></div><div class=\"code c3\"></div>" +
        "<div class=\"bar\"></div><div class=\"prompt\"></div><div class=\"prog\"></div>" +
        "<div class=\"wd d1\"></div><div class=\"wd d2\"></div><div class=\"wd d3\"></div>" +
        "<div class=\"kbd\"></div><div class=\"key k1\"></div><div class=\"key k2\"></div><div class=\"key k3\"></div>" +
        "<div class=\"mug\"></div><div class=\"steam s1\"></div><div class=\"steam s2\"></div>" +
        "<div class=\"chair back\"></div><div class=\"chair seat\"></div><div class=\"chair post\"></div>" +
        "<div class=\"body\"></div>" +
        "<div class=\"sig g1\"></div><div class=\"sig g2\"></div><div class=\"sig g3\"></div>" +
        "<div class=\"th b1\"></div><div class=\"th b2\"></div><div class=\"th b3\"></div>" +
        "<div class=\"head\"><div class=\"ant\"></div><div class=\"bulb\"></div><div class=\"skull\"></div>" +
        "<div class=\"eye\"></div><div class=\"pupil\"></div><div class=\"mouth\"></div></div>" +
        "<div class=\"tap t1\"><div class=\"arm a1\"></div></div><div class=\"tap t2\"><div class=\"arm a2\"></div></div>" +
        "</div>";

    /// <summary>
    /// What the turn is doing right now, as the robot's animation and the word beside it. Both come from here, so
    /// the word always names what the animation shows: the running tool, else writing the answer, else thinking
    /// (nothing back yet, or a tool just finished and the model has not answered).
    /// </summary>
    private static (string Mode, string Verb, TranscriptItem? Tool) Activity(AgentSession s)
    {
        if (s.Items.LastOrDefault(i => i is { Kind: TranscriptKind.Tool, ToolStatus: ToolStatus.Running }) is { } tool)
        {
            var (mode, verb) = tool.ToolName switch
            {
                "Read" or "Glob" or "Grep" or "NotebookRead" => ("read", "Reading"),
                "Edit" or "MultiEdit" or "Write" or "NotebookEdit" => ("type", "Editing"),
                "WebFetch" or "WebSearch" => ("search", "Searching"),
                "Task" or "Agent" => ("wait", "Waiting on"),
                "Bash" => ("run", tool.Background ? "Started" : "Running"),
                "Skill" => ("run", "Using"),
                _ => ("run", "Calling"),
            };
            return (mode, verb, tool);
        }
        return s.Items.LastOrDefault(i => i.Kind is TranscriptKind.Assistant or TranscriptKind.Thinking
                or TranscriptKind.User or TranscriptKind.Tool)?.Kind
            is TranscriptKind.Assistant ? ("type", "Writing", null) : ("think", "Thinking", null);
    }

    /// <summary>The word for a robot mode shown without a turn (<c>--action robot:&lt;mode&gt;</c>).</summary>
    private static string RobotWord(string mode) => mode switch
    {
        "type" => "Writing",
        "read" => "Reading",
        "search" => "Searching",
        "run" => "Running",
        "wait" => "Waiting",
        _ => "Thinking",
    };

    /// <summary>The working line's text: the activity's word, the tool and its argument, and the turn's clock.</summary>
    private static string WorkingLine(AgentSession s, string verb, TranscriptItem? tool)
    {
        var clock = s.TurnStarted is { } started ? Clock((long)(DateTimeOffset.UtcNow - started).TotalMilliseconds) : "";
        return tool is null
            ? verb + clock
            : $"{verb} <b>{Markup.E(tool.ToolName ?? "")}</b> {Markup.E(Markup.Trim(ToolArg(tool), 80))}{clock}";
    }

    private static string Clock(long milliseconds) => $"<span class=\"dim\"> · {TurnSummary.Elapsed(milliseconds)}</span>";

    private List<string> _shots = [];
    private int _shot;

    private void StepShot(int by)
    {
        if (_shots.Count == 0) return;
        _shot = (_shot + by % _shots.Count + _shots.Count) % _shots.Count;
        RenderLightbox();
    }

    /// <summary>The full-window picture viewer: every picture the session was sent, in the order they were sent.</summary>
    private void RenderLightbox()
    {
        SetHidden("lightbox-backdrop", _shots.Count == 0);
        if (_shots.Count == 0)
            return;
        var path = _shots[_shot];
        SetText("lightbox-name", path.Replace(Home, "~", StringComparison.Ordinal));
        SetText("lightbox-count", $"{_shot + 1} / {_shots.Count}");
        SetRml("lightbox-body", $"<img src=\"{Markup.E(path)}\"/>");
    }

    /// <summary>Attached pictures under the message that sent them; a click opens the viewer.</summary>
    private static void AppendShots(StringBuilder sb, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            return;
        sb.Append("<div class=\"msg-shots row\">");
        foreach (var path in paths)
            sb.Append($"<img class=\"msg-shot\" src=\"{Markup.E(path)}\" {Markup.Act("lightbox", path)}/>");
        sb.Append("</div>");
    }

    private static string ToolLine(TranscriptItem item) =>
        $"<b>{Markup.E(item.ToolName ?? "")}</b> {Markup.E(Markup.Trim(ToolArg(item), 140))}";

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
