using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Claude;

public enum SessionState { Idle, Working, NeedsYou, Exited, Error }

/// <summary>What every agent's session is started with; each agent adds its own.</summary>
public abstract record SessionOptions
{
    public string WorkingDirectory { get; init; } = "";
    /// <summary>acceptEdits, auto, bypassPermissions, manual, dontAsk, plan, default; null = the agent's default.</summary>
    public string? PermissionMode { get; init; }
    public string? Model { get; init; }
    public string? ResumeSessionId { get; init; }
}

/// <summary>
/// One agent child process that speaks JSON lines both ways (Claude Code, Codex). Output is read on a background
/// thread and queued; the caller applies it with <see cref="DrainChanges"/>, so <see cref="Items"/> is only ever
/// touched on the caller's thread. An agent's own protocol is in its subclass, which turns it into <see cref="ClaudeEvent"/>s.
/// </summary>
public abstract class AgentSession : IDisposable
{
    private readonly ConcurrentQueue<ClaudeEvent> queue = new();
    private readonly TranscriptBuilder transcript = new();
    private readonly object writeLock = new();
    private SessionOptions options;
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

    protected AgentSession(SessionOptions options)
    {
        this.options = options;
        SessionId = options.ResumeSessionId;
        Model = options.Model;
        Queued = queued.AsReadOnly();
        PendingPermissions = permissions.AsReadOnly();
    }

    /// <summary>The CLI's name, for its threads and its exit message.</summary>
    protected abstract string AgentName { get; }
    protected abstract string ExecutablePath { get; }
    protected abstract IReadOnlyList<string> Arguments();
    protected abstract ClaudeEvent? Parse(string line);
    protected abstract void SendTurn(string text);
    protected abstract void SendInterrupt();
    protected abstract void SendAnswer(PermissionRequestEvent request, bool allow, bool always, IReadOnlyDictionary<string, string>? answers);

    /// <summary>The process has just started; nothing has been written to it yet.</summary>
    protected virtual void OnStarted() { }

    /// <summary>Changed options need a new process; false when the agent takes them with the next turn.</summary>
    protected virtual bool RestartsForOptions => true;

    /// <summary>Turns report what they cost; false on a subscription that does not.</summary>
    public virtual bool ReportsCost => true;

    protected bool Interrupting => interrupting;

    public SessionOptions Options => options;
    public string? SessionId { get; protected set; }
    public SessionState State { get; private set; } = SessionState.Idle;
    public string? Model { get; private set; }

    /// <summary>What the CLI loaded for this session; null until the first turn sends system/init, and always for Codex.</summary>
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
        if (process is { HasExited: false } && !(optionsChanged && RestartsForOptions))
            return;
        Stop(restarting: true);
        var info = ProcessRunner.CreateStartInfo(ExecutablePath, Arguments(), options.WorkingDirectory);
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
            Fail($"Could not start {ExecutablePath}: {e.Message}");
            return;
        }

        optionsChanged = false;
        costBase = TotalCostUsd;
        processCost = 0;
        process = p;
        while (stderrTail.TryDequeue(out _)) { }
        OnStarted();
        new Thread(() => ReadStdout(p)) { IsBackground = true, Name = AgentName + "-stdout" }.Start();
        new Thread(() => ReadStderr(p)) { IsBackground = true, Name = AgentName + "-stderr" }.Start();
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
        SendTurn(text);
    }

    /// <summary>Drops a queued message by index; out of range does nothing.</summary>
    public void Unqueue(int index)
    {
        if (index < 0 || index >= queued.Count)
            return;
        queued.RemoveAt(index);
        Version++;
    }

    /// <summary>Asks the agent to stop the current turn; the turn's result brings the state back to Idle.</summary>
    public void Interrupt()
    {
        if (process is not { HasExited: false } || !InTurn)
            return;
        interrupting = true;
        foreach (var r in permissions.ToList())
            AnswerPermission(r.RequestId, allow: false);
        SendInterrupt();
    }

    /// <summary>Changes permission mode, model, tools; they apply from the next Send, which resumes the session in a new process where the agent needs one.</summary>
    public void UpdateOptions(SessionOptions newOptions)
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

    protected void Answer(string requestId, bool allow, bool always, IReadOnlyDictionary<string, string>? answers)
    {
        var index = permissions.FindIndex(r => r.RequestId == requestId);
        if (index < 0)
            return;
        var request = permissions[index];
        permissions.RemoveAt(index);
        // The CLI lists this call in the result's permission_denials too; the user already said no to it.
        if (!allow && request.ToolUseId is { } id)
            deniedHere.Add(id);
        SendAnswer(request, allow, always, answers);
        if (permissions.Count == 0 && State == SessionState.NeedsYou)
            State = SessionState.Working;
        Version++;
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
        if (Parse(line) is { } ev)
            HandleEvent(ev);
    }

    internal void HandleEvent(ClaudeEvent ev)
    {
        queue.Enqueue(ev);
        UiWake.Request();
    }

    protected virtual void Apply(ClaudeEvent ev)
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
                    Usage = used.ContextWindow > 0 ? used : used with { ContextWindow = contextWindow };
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
                if (permissions.RemoveAll(r => r.RequestId == pc.RequestId) > 0 && permissions.Count == 0 && State == SessionState.NeedsYou)
                    State = SessionState.Working;
                break;
            case ProcessExitedEvent e when e.Source is null || e.Source == process:
                process = null;
                permissions.Clear();
                if (e.ExitCode != 0 && !interrupting && State != SessionState.Exited)
                {
                    State = SessionState.Error;
                    transcript.Add(TranscriptKind.Error, e.StderrTail.Length > 0 ? e.StderrTail : $"{AgentName} exited with code {e.ExitCode}");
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
        transcript.Add(TranscriptKind.Result, TurnSummary.Line(r.DurationMs, r.Usage, ReportsCost ? r.TotalCostUsd : null));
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

    protected void WriteLine(string line)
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
