using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Claude;

public enum SessionState { Idle, Working, NeedsYou, Exited, Error }

public sealed record ClaudeSessionOptions
{
    public string WorkingDirectory { get; init; } = "";
    /// <summary>acceptEdits, auto, bypassPermissions, manual, dontAsk, plan, default; null = the CLI default.</summary>
    public string? PermissionMode { get; init; }
    public string? Model { get; init; }
    public string? ResumeSessionId { get; init; }
    public IReadOnlyList<string> AllowedTools { get; init; } = [];
    public string ClaudePath { get; init; } = "claude";

    /// <summary>Passes --allow-dangerously-skip-permissions: bypass mode becomes available, not the starting mode.</summary>
    public bool AllowBypassPermissions { get; init; }

    /// <summary>Passed as --append-system-prompt on every start, --resume included (the OpenUI prompt).</summary>
    public string? AppendSystemPrompt { get; init; }
}

/// <summary>
/// One Claude Code child process (stream-json both ways). Output is read on a background thread and queued; the caller
/// applies it with <see cref="DrainChanges"/>, so <see cref="Items"/> is only ever touched on the caller's thread.
/// </summary>
public sealed class ClaudeSession : IDisposable
{
    private readonly ConcurrentQueue<ClaudeEvent> queue = new();
    private readonly TranscriptBuilder transcript = new();
    private readonly object writeLock = new();
    private ClaudeSessionOptions options;
    private System.Diagnostics.Process? process;
    private readonly ConcurrentQueue<string> stderrTail = new();
    private decimal costBase;
    private decimal processCost;
    private bool interrupting;
    private bool optionsChanged;
    private bool hasUserTitle;
    private int contextWindow;
    private readonly List<string> queued = [];
    private readonly List<PermissionRequestEvent> permissions = [];
    private readonly HashSet<string> deniedHere = [];

    public ClaudeSession(ClaudeSessionOptions options)
    {
        this.options = options;
        SessionId = options.ResumeSessionId;
        Model = options.Model;
        Queued = queued.AsReadOnly();
        PendingPermissions = permissions.AsReadOnly();
    }

    public ClaudeSessionOptions Options => options;
    public string? SessionId { get; private set; }
    public SessionState State { get; private set; } = SessionState.Idle;
    public string? Model { get; private set; }

    /// <summary>What the CLI loaded for this session; null until the first turn sends system/init.</summary>
    public SessionContext? Context { get; private set; }

    /// <summary>
    /// What the newest request read, with the context window from the newest result. Null until a message carries
    /// usage, and never cleared by one that does not.
    /// </summary>
    public TokenUsage? Usage { get; private set; }
    public string Title { get; private set; } = "New session";
    public IReadOnlyList<string> PendingPermissionTools { get; private set; } = [];

    /// <summary>Tool calls the CLI is waiting on an answer for (<see cref="AnswerPermission"/>); State is NeedsYou meanwhile.</summary>
    public IReadOnlyList<PermissionRequestEvent> PendingPermissions { get; }

    /// <summary>A turn is running: working, or paused on a permission prompt.</summary>
    public bool InTurn => State == SessionState.Working || permissions.Count > 0;

    /// <summary>Messages typed while the turn was running; the next idle turn sends the first of them.</summary>
    public IReadOnlyList<string> Queued { get; }

    /// <summary>
    /// The turn ended needing you, or the process stopped, with messages still queued: they are not sent on their own
    /// after that, because by then they may answer a question that is no longer the one on the table.
    /// </summary>
    public bool QueueHeld { get; private set; }

    /// <summary>When the running turn was sent, so the UI can show how long it has been going; null between turns.</summary>
    public DateTimeOffset? TurnStarted { get; private set; }
    public decimal TotalCostUsd => costBase + processCost;
    public long Version { get; private set; }
    public IReadOnlyList<TranscriptItem> Items => transcript.Items;

    /// <summary>Shows the history of a stored session before the first Send (see <see cref="ClaudeSessionStore.LoadTranscript"/>).</summary>
    public void LoadHistory(IReadOnlyList<TranscriptItem> history)
    {
        transcript.Items.InsertRange(0, history);
        if (!hasUserTitle && history.FirstOrDefault(i => i.Kind == TranscriptKind.User) is { } first)
        {
            Title = SessionTitles.Trim(first.Text);
            hasUserTitle = true;
        }

        Version++;
    }

    /// <summary>Starts the process now; Send starts it on demand too.</summary>
    public void Start()
    {
        if (process is { HasExited: false } && !optionsChanged)
            return;
        Stop(restarting: true);
        var info = ProcessRunner.CreateStartInfo(options.ClaudePath, BuildArgs(options, SessionId), options.WorkingDirectory);
        info.RedirectStandardInput = true;
        info.StandardInputEncoding = new UTF8Encoding(false);
        var p = new System.Diagnostics.Process { StartInfo = info, EnableRaisingEvents = false };
        try
        {
            p.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            p.Dispose();
            Fail($"Could not start {options.ClaudePath}: {e.Message}");
            return;
        }

        optionsChanged = false;
        costBase = TotalCostUsd;
        processCost = 0;
        process = p;
        while (stderrTail.TryDequeue(out _)) { }
        new Thread(() => ReadStdout(p)) { IsBackground = true, Name = "claude-stdout" }.Start();
        new Thread(() => ReadStderr(p)) { IsBackground = true, Name = "claude-stderr" }.Start();
    }

    /// <summary>Sends a message, or queues it when a turn is already running.</summary>
    public void Send(string text)
    {
        if (InTurn)
        {
            queued.Add(text);
            Version++;
            return;
        }

        transcript.Add(TranscriptKind.User, text);
        if (!hasUserTitle)
        {
            Title = SessionTitles.Trim(text);
            hasUserTitle = true;
        }

        PendingPermissionTools = [];
        interrupting = false;
        QueueHeld = false;
        TurnStarted = DateTimeOffset.UtcNow;
        State = SessionState.Working;
        Version++;
        Start();
        if (process is null)
            return;
        WriteLine(UserLine(text));
    }

    /// <summary>Drops a queued message by index; out of range does nothing.</summary>
    public void Unqueue(int index)
    {
        if (index < 0 || index >= queued.Count)
            return;
        queued.RemoveAt(index);
        Version++;
    }

    /// <summary>Asks the CLI to stop the current turn (control_request interrupt); the turn's result brings the state back to Idle.</summary>
    public void Interrupt()
    {
        if (process is not { HasExited: false } || !InTurn)
            return;
        interrupting = true;
        foreach (var r in permissions.ToList())
            AnswerPermission(r.RequestId, allow: false);
        WriteLine("{\"type\":\"control_request\",\"request_id\":\"" + Guid.NewGuid().ToString("N") + "\",\"request\":{\"subtype\":\"interrupt\"}}");
    }

    /// <summary>Changes permission mode, model, tools; a running process is stopped and the next Send resumes the session.</summary>
    public void UpdateOptions(ClaudeSessionOptions newOptions)
    {
        options = newOptions;
        optionsChanged = true;
    }

    /// <summary>
    /// Answers a pending permission prompt. <paramref name="always"/> also sends the CLI's own suggestion back (such as
    /// "accept edits for this session"), so it stops asking. Unknown ids do nothing.
    /// </summary>
    public void AnswerPermission(string requestId, bool allow, bool always = false) =>
        Answer(requestId, allow, always, answers: null);

    /// <summary>Answers a pending AskUserQuestion request: allowed, with the picks (question text to label).</summary>
    public void AnswerQuestions(string requestId, IReadOnlyDictionary<string, string> answers) =>
        Answer(requestId, allow: true, always: false, answers);

    private void Answer(string requestId, bool allow, bool always, IReadOnlyDictionary<string, string>? answers)
    {
        var index = permissions.FindIndex(r => r.RequestId == requestId);
        if (index < 0)
            return;
        var request = permissions[index];
        permissions.RemoveAt(index);
        // The CLI lists this call in the result's permission_denials too; the user already said no to it.
        if (!allow && request.ToolUseId is { } id)
            deniedHere.Add(id);
        WriteLine(PermissionResponseLine(request, allow, always, interrupt: interrupting, answers));
        if (permissions.Count == 0 && State == SessionState.NeedsYou)
            State = SessionState.Working;
        Version++;
    }

    /// <summary>Allows the denied tools, restarts with --resume and asks Claude to continue.</summary>
    public void AllowAndRetry(IEnumerable<string> tools)
    {
        var list = tools.ToList();
        UpdateOptions(options with { AllowedTools = options.AllowedTools.Concat(list).Distinct().ToList() });
        Send($"Permission granted for: {string.Join(", ", list)}. Please continue.");
    }

    public void Stop() => Stop(restarting: false);

    public void Dispose() => Stop(restarting: false);

    private void Stop(bool restarting)
    {
        var p = process;
        process = null;
        if (p is null)
            return;
        try { p.StandardInput.Close(); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        if (!restarting)
        {
            State = SessionState.Exited;
            Version++;
        }
    }

    /// <summary>Applies everything the reader thread queued; call it once per frame from the owning thread.</summary>
    public int DrainChanges()
    {
        var n = 0;
        while (queue.TryDequeue(out var ev))
        {
            Apply(ev);
            n++;
        }

        return n;
    }

    /// <summary>Feeds one stdout line as if it came from the process. For tests; the reader thread uses the same path.</summary>
    internal void HandleLine(string line)
    {
        if (StreamJsonParser.Parse(line) is { } ev)
            HandleEvent(ev);
    }

    internal void HandleEvent(ClaudeEvent ev)
    {
        queue.Enqueue(ev);
        UiWake.Request();
    }

    private void Apply(ClaudeEvent ev)
    {
        Version++;
        switch (ev)
        {
            case SystemInitEvent init:
                SessionId = init.SessionId ?? SessionId;
                Model = init.Model ?? Model;
                Context = init.Context;
                break;
            case AssistantEvent a:
                if (a.Model is not null)
                    Model = a.Model;
                if (a is { IsSidechain: false, Usage: { } used })
                    Usage = used with { ContextWindow = contextWindow };
                transcript.Apply(a);
                break;
            case UserEvent u:
                transcript.Apply(u);
                break;
            // shortcut: an ack is told apart by num_turns 0 on a result that is not an error; upgrade if the CLI
            // ever ends a real turn with no turns in it.
            case ResultEvent { IsError: false, NumTurns: 0 }:
                break;
            case ResultEvent r:
                permissions.Clear();
                ApplyResult(r);
                break;
            case PermissionRequestEvent pr:
                permissions.Add(pr);
                State = SessionState.NeedsYou;
                break;
            case PermissionCancelEvent pc:
                permissions.RemoveAll(r => r.RequestId == pc.RequestId);
                if (permissions.Count == 0 && State == SessionState.NeedsYou)
                    State = SessionState.Working;
                break;
            case ProcessExitedEvent e when e.Source is null || e.Source == process:
                process = null;
                permissions.Clear();
                if (e.ExitCode != 0 && !interrupting && State != SessionState.Exited)
                {
                    State = SessionState.Error;
                    transcript.Add(TranscriptKind.Error, e.StderrTail.Length > 0 ? e.StderrTail : $"claude exited with code {e.ExitCode}");
                }
                else
                    State = SessionState.Exited;
                if (queued.Count > 0)
                    QueueHeld = true;
                break;
        }
    }

    private void ApplyResult(ResultEvent r)
    {
        SessionId = r.SessionId ?? SessionId;
        processCost = r.TotalCostUsd;
        // A result's usage is the turn added up; keep its context window, not its token counts.
        if (r.Usage is { ContextWindow: > 0 } ru)
        {
            contextWindow = ru.ContextWindow;
            Usage = (Usage ?? ru) with { ContextWindow = contextWindow };
        }
        transcript.Add(TranscriptKind.Result, TurnSummary.Line(r.DurationMs, r.Usage, r.TotalCostUsd));
        if (interrupting)
        {
            interrupting = false;
            PendingPermissionTools = [];
            State = SessionState.Idle;
            SendQueued();
            return;
        }

        PendingPermissionTools = r.PermissionDenials.Where(d => d.ToolUseId is null || !deniedHere.Contains(d.ToolUseId))
            .Select(d => d.ToolName).Distinct().ToList();
        deniedHere.Clear();
        // A failed --resume says why in "errors" and leaves "result" empty; without this the turn stops with no reason.
        var why = string.IsNullOrWhiteSpace(r.Text) ? string.Join('\n', r.Errors ?? []) : r.Text!;
        if (r.IsError && why.Length > 0)
            transcript.Add(TranscriptKind.Error, why);
        State = r.IsError || PendingPermissionTools.Count > 0 ? SessionState.NeedsYou : SessionState.Idle;
        SendQueued();
    }

    /// <summary>The turn ended cleanly: send the message that was waiting, if any; otherwise hold the queue.</summary>
    private void SendQueued()
    {
        if (queued.Count == 0)
            return;
        if (State != SessionState.Idle)
        {
            QueueHeld = true;
            return;
        }

        if (QueueHeld)
            return;
        var next = queued[0];
        queued.RemoveAt(0);
        Send(next);
    }

    private void Fail(string message)
    {
        State = SessionState.Error;
        transcript.Add(TranscriptKind.Error, message);
        Version++;
    }

    internal static List<string> BuildArgs(ClaudeSessionOptions o, string? sessionId)
    {
        // --permission-prompt-tool stdio: a tool that needs approval asks over stdout (control_request can_use_tool).
        var args = new List<string> { "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--permission-prompt-tool", "stdio", "--chrome" };
        if (o.PermissionMode is { Length: > 0 } mode)
            args.AddRange(["--permission-mode", mode]);
        if (o.AllowBypassPermissions)
            args.Add("--allow-dangerously-skip-permissions");
        if (o.Model is { Length: > 0 } model)
            args.AddRange(["--model", model]);
        if ((sessionId ?? o.ResumeSessionId) is { Length: > 0 } id)
            args.AddRange(["--resume", id]);
        if (o.AllowedTools.Count > 0)
            args.AddRange(["--allowedTools", string.Join(',', o.AllowedTools)]);
        if (o.AppendSystemPrompt is { Length: > 0 } prompt)
            args.AddRange(["--append-system-prompt", prompt]);
        return args;
    }

    internal static string UserLine(string text)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("type", "user");
            w.WriteStartObject("message");
            w.WriteString("role", "user");
            w.WriteStartArray("content");
            w.WriteStartObject();
            w.WriteString("type", "text");
            w.WriteString("text", text);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    internal static string PermissionResponseLine(PermissionRequestEvent request, bool allow, bool always, bool interrupt,
        IReadOnlyDictionary<string, string>? answers = null)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("type", "control_response");
            w.WriteStartObject("response");
            w.WriteString("subtype", "success");
            w.WriteString("request_id", request.RequestId);
            w.WriteStartObject("response");
            if (allow)
            {
                w.WriteString("behavior", "allow");
                w.WriteStartObject("updatedInput");
                if (request.Input.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in request.Input.EnumerateObject())
                    {
                        if (answers is null || prop.Name != "answers")
                            prop.WriteTo(w);
                    }
                }

                if (answers is not null)
                {
                    w.WriteStartObject("answers");
                    foreach (var (question, answer) in answers)
                        w.WriteString(question, answer);
                    w.WriteEndObject();
                }

                w.WriteEndObject();

                if (always && request.CanAlwaysAllow)
                {
                    w.WritePropertyName("updatedPermissions");
                    request.Suggestions.WriteTo(w);
                }
            }
            else
            {
                w.WriteString("behavior", "deny");
                w.WriteString("message", "The user denied this tool call.");
                if (interrupt)
                    w.WriteBoolean("interrupt", true);
            }

            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private void WriteLine(string line)
    {
        var p = process;
        if (p is null)
            return;
        try
        {
            lock (writeLock)
            {
                p.StandardInput.WriteLine(line);
                p.StandardInput.Flush();
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // The process died; the reader thread reports the exit.
        }
    }

    private void ReadStdout(System.Diagnostics.Process p)
    {
        try
        {
            string? line;
            while ((line = p.StandardOutput.ReadLine()) is not null)
                HandleLine(line);
            p.WaitForExit();
            HandleEvent(new ProcessExitedEvent(p, p.ExitCode, string.Join('\n', stderrTail)));
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
        {
            HandleEvent(new ProcessExitedEvent(p, -1, e.Message));
        }
    }

    private void ReadStderr(System.Diagnostics.Process p)
    {
        try
        {
            string? line;
            while ((line = p.StandardError.ReadLine()) is not null)
            {
                stderrTail.Enqueue(line);
                while (stderrTail.Count > 20)
                    stderrTail.TryDequeue(out _);
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
        {
        }
    }
}
