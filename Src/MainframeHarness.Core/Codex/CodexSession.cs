using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Codex;

public sealed record CodexSessionOptions : SessionOptions
{
    public string CodexPath { get; init; } = "codex";
}

/// <summary>
/// A ChatGPT session: one <c>codex app-server</c> process, on the login Codex keeps. Its messages are translated on
/// the thread that calls <see cref="AgentSession.DrainChanges"/>, so the handshake and the requests need no locks.
/// https://developers.openai.com/codex/app-server
/// </summary>
public sealed class CodexSession(CodexSessionOptions options) : AgentSession(options)
{
    private sealed record Line(JsonElement Message) : ClaudeEvent;

    private static readonly JsonElement CanAlways = CodexJson.Element(new JsonObject { ["a"] = new JsonArray("acceptForSession") }).Get("a")!.Value;

    private readonly Dictionary<long, string> calls = [];
    private readonly Dictionary<string, JsonElement> asked = [];
    private readonly Dictionary<string, string> editPaths = [];
    private CodexItems items = new();
    private long lastCall;
    private int lastAsk;
    private bool threadOpen;
    private string? waiting;
    private string? turnId;
    private TokenUsage? beforeTurn;
    private TokenUsage? total;

    protected override string AgentName => "codex";
    protected override string ExecutablePath => ((CodexSessionOptions)Options).CodexPath;
    protected override IReadOnlyList<string> Arguments() => ["app-server"];

    // Model, folder, approvals and sandbox go with every turn.
    protected override bool RestartsForOptions => false;

    public override bool ReportsCost => false;

    protected override ClaudeEvent? Parse(string line) => CodexJson.Parse(line) is { } message ? new Line(message) : null;

    protected override void OnStarted()
    {
        calls.Clear();
        asked.Clear();
        items = new CodexItems();
        threadOpen = false;
        turnId = null;
        Call("initialize", CodexJson.InitializeParams());
    }

    protected override void SendTurn(string text)
    {
        waiting = text;
        if (threadOpen)
            StartTurn();
    }

    protected override void SendInterrupt()
    {
        // Before Codex names the turn there is nothing to stop; its id arriving sends this again.
        if (turnId is { } turn)
            Call("turn/interrupt", new JsonObject { ["threadId"] = SessionId, ["turnId"] = turn });
    }

    protected override void SendAnswer(PermissionRequestEvent request, bool allow, bool always, IReadOnlyDictionary<string, string>? answers)
    {
        if (asked.Remove(request.RequestId, out var id))
            Reply(id, new JsonObject { ["decision"] = allow ? always ? "acceptForSession" : "accept" : Interrupting ? "cancel" : "decline" });
    }

    protected override void Apply(ClaudeEvent ev)
    {
        if (ev is not Line { Message: var m })
        {
            base.Apply(ev);
            return;
        }

        var parameters = m.Get("params") ?? default;
        if (m.Str("method") is not { } method)
            OnReply(m);
        else if (m.Get("id") is { } id)
            OnAsked(id, method, parameters);
        else if (parameters.Str("threadId") == SessionId) // a subagent's thread reports here too
            OnNotification(method, parameters);
    }

    private void OnReply(JsonElement m)
    {
        if (!calls.Remove(m.Long("id"), out var method))
            return;
        if (m.Get("error") is { } error)
        {
            if (method != "turn/interrupt") // a turn that ended by itself in the meantime
                FailTurn(error.Str("message") ?? method + " failed");
            return;
        }

        var result = m.Get("result") ?? default;
        switch (method)
        {
            case "initialize":
                WriteLine(CodexJson.Initialized);
                var open = new JsonObject { ["cwd"] = Options.WorkingDirectory };
                if (Options.Model is { Length: > 0 } model)
                    open["model"] = model;
                if (SessionId is { } resume)
                {
                    open["threadId"] = resume;
                    open["excludeTurns"] = true;
                }

                Call(SessionId is null ? "thread/start" : "thread/resume", open);
                break;
            case "thread/start" or "thread/resume":
                threadOpen = true;
                SessionId = result.Get("thread")?.Str("id") ?? SessionId;
                base.Apply(new AssistantEvent(null, result.Str("model"), [], false, false));
                if (waiting is not null)
                    StartTurn();
                break;
            case "turn/start":
                TurnNamed(result.Get("turn")?.Str("id"));
                break;
        }
    }

    private void OnNotification(string method, JsonElement p)
    {
        switch (method)
        {
            case "turn/started":
                TurnNamed(p.Get("turn")?.Str("id"));
                break;
            case "item/agentMessage/delta":
                if (p.Str("itemId") is { } itemId && p.Str("delta") is { Length: > 0 } delta)
                    base.Apply(items.Delta(itemId, delta));
                break;
            case "item/started" when p.Get("item") is { } item:
                if (item.Str("type") == "fileChange" && item.Str("id") is { } edit)
                    editPaths[edit] = CodexItems.Paths(item);
                if (items.Started(item) is { } started)
                    base.Apply(started);
                break;
            case "item/completed" when p.Get("item") is { } item:
                foreach (var ev in items.Completed(item))
                    base.Apply(ev);
                break;
            case "turn/plan/updated":
                base.Apply(CodexItems.Plan(p));
                break;
            case "thread/tokenUsage/updated" when p.Get("tokenUsage") is { } usage:
                var window = (int)usage.Long("modelContextWindow");
                var last = Tokens(usage.Get("last") ?? default, window);
                total = Tokens(usage.Get("total") ?? default, window);
                beforeTurn ??= Less(total, last);
                base.Apply(new AssistantEvent(null, null, [], false, false, last));
                break;
            case "model/rerouted":
                base.Apply(new AssistantEvent(null, p.Str("toModel"), [], false, false));
                break;
            case "serverRequest/resolved" when p.Get("requestId") is { } resolved:
                foreach (var key in asked.Where(a => a.Value.GetRawText() == resolved.GetRawText()).Select(a => a.Key).ToList())
                {
                    asked.Remove(key);
                    base.Apply(new PermissionCancelEvent(key));
                }

                break;
            case "turn/completed" when p.Get("turn") is { } turn:
                EndTurn(turn);
                break;
        }
    }

    /// <summary>Codex waits for an answer to these: a command, an edit, or something the harness has no prompt for.</summary>
    private void OnAsked(JsonElement id, string method, JsonElement p)
    {
        (string Tool, string Name, string Value)? prompt = method switch
        {
            "item/commandExecution/requestApproval" when p.Get("networkApprovalContext") is { } net =>
                ("Network", "host", $"{net.Str("protocol")} {net.Str("host")}"),
            "item/commandExecution/requestApproval" => ("Bash", "command", p.Str("command") ?? p.Str("reason") ?? "a command Codex did not name"),
            "item/fileChange/requestApproval" => ("Edit", "file_path",
                (editPaths.GetValueOrDefault(p.Str("itemId") ?? "") ?? "files Codex did not name")
                + (p.Str("grantRoot") is { } root ? $" (and anything else under {root})" : "")),
            _ => null,
        };
        if (prompt is { } ask)
        {
            var key = "codex" + (++lastAsk).ToString(CultureInfo.InvariantCulture);
            asked[key] = id;
            var always = p.Get("availableDecisions") is not { } offered || offered.GetRawText().Contains("\"acceptForSession\"", StringComparison.Ordinal);
            base.Apply(new PermissionRequestEvent(key, ask.Tool, CodexJson.Element(new JsonObject { [ask.Name] = ask.Value }),
                p.Str("reason"), p.Str("itemId"), always ? CanAlways : default));
            return;
        }

        // Refused rather than left waiting, and said so: extra permissions, MCP forms, questions, client tools.
        switch (method)
        {
            case "item/permissions/requestApproval":
                Reply(id, new JsonObject { ["permissions"] = new JsonObject() });
                break;
            case "mcpServer/elicitation/request":
                Reply(id, new JsonObject { ["action"] = "decline" });
                break;
            case "item/tool/requestUserInput":
                Reply(id, new JsonObject { ["answers"] = new JsonObject() });
                break;
            default:
                WriteLine(new JsonObject
                {
                    ["id"] = JsonNode.Parse(id.GetRawText()),
                    ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Not supported by this client" },
                }.ToJsonString());
                break;
        }

        base.Apply(new AssistantEvent(null, null, [new TextBlock($"(Codex asked for something the harness cannot answer yet, so it was refused: `{method}`)")], false, false));
    }

    private void StartTurn()
    {
        var text = waiting!;
        waiting = null;
        beforeTurn = total;
        var input = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text });
        foreach (var image in MessageImages.From(text))
            input.Add(new JsonObject { ["type"] = "localImage", ["path"] = image });
        var (approval, sandbox) = Permissions(Options.PermissionMode);
        var turn = new JsonObject
        {
            ["threadId"] = SessionId,
            ["input"] = input,
            ["cwd"] = Options.WorkingDirectory,
            ["approvalPolicy"] = approval,
            ["approvalsReviewer"] = "user",
            ["sandboxPolicy"] = new JsonObject { ["type"] = sandbox },
        };
        if (Options.Model is { Length: > 0 } model)
        {
            turn["model"] = model;
            base.Apply(new AssistantEvent(null, model, [], false, false));
        }

        Call("turn/start", turn);
    }

    /// <summary>A permission mode as Codex's approval policy and sandbox. Only Bypass leaves the sandbox.</summary>
    internal static (string Approval, string Sandbox) Permissions(string? mode) => mode switch
    {
        "plan" => ("on-request", "readOnly"),
        "dontAsk" => ("never", "workspaceWrite"),
        "bypassPermissions" => ("never", "dangerFullAccess"),
        _ => ("on-request", "workspaceWrite"),
    };

    private void TurnNamed(string? id)
    {
        if (id is null || id == turnId)
            return;
        turnId = id;
        if (Interrupting)
            SendInterrupt();
    }

    private void EndTurn(JsonElement turn)
    {
        turnId = null;
        asked.Clear();
        editPaths.Clear();
        var usage = total is { } t ? Less(t, beforeTurn) : null;
        // A stopped turn ends without completing the command it was running.
        foreach (var open in Items.Where(i => i is { Kind: TranscriptKind.Tool, ToolStatus: ToolStatus.Running }))
            open.ToolStatus = ToolStatus.Error;
        if (turn.Str("status") != "failed")
        {
            base.Apply(new ResultEvent(false, turn.Long("durationMs"), 0, SessionId, null, [], usage, NumTurns: 1));
            return;
        }

        var error = turn.Get("error") ?? default;
        var message = error.Str("message") ?? "The turn failed.";
        if (error.Str("codexErrorInfo") == "unauthorized")
            message = $"{AuthError.CodexPhrase}: {message}";
        FailTurn(message, turn.Long("durationMs"), usage);
    }

    private void FailTurn(string message, long durationMs = 0, TokenUsage? usage = null)
    {
        waiting = null;
        base.Apply(new ResultEvent(true, durationMs, 0, SessionId, message, [], usage, NumTurns: 1));
    }

    /// <summary>Codex counts cached tokens as part of the input; the harness keeps them apart.</summary>
    private static TokenUsage Tokens(JsonElement u, int window)
    {
        var cached = u.Long("cachedInputTokens");
        return new TokenUsage(u.Long("inputTokens") - cached, u.Long("outputTokens"), cached, 0, window);
    }

    private static TokenUsage Less(TokenUsage a, TokenUsage? b) =>
        b is null ? a : a with { Input = a.Input - b.Input, Output = a.Output - b.Output, CacheRead = a.CacheRead - b.CacheRead };

    private void Call(string method, JsonObject parameters)
    {
        calls[++lastCall] = method;
        WriteLine(CodexJson.Request(lastCall, method, parameters));
    }

    private void Reply(JsonElement id, JsonObject result) =>
        WriteLine(new JsonObject { ["id"] = JsonNode.Parse(id.GetRawText()), ["result"] = result }.ToJsonString());
}
