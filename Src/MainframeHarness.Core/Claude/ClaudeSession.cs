using System.Text;
using System.Text.Json;

namespace MainframeHarness.Core.Claude;

public sealed record ClaudeSessionOptions : SessionOptions
{
    public IReadOnlyList<string> AllowedTools { get; init; } = [];
    public string ClaudePath { get; init; } = "claude";

    /// <summary>Passes --allow-dangerously-skip-permissions: bypass mode becomes available, not the starting mode.</summary>
    public bool AllowBypassPermissions { get; init; }

    /// <summary>Passed as --append-system-prompt on every start, --resume included (the OpenUI prompt).</summary>
    public string? AppendSystemPrompt { get; init; }
}

/// <summary>A Claude Code session: the <c>claude</c> CLI in stream-json mode, both ways.</summary>
public sealed class ClaudeSession(ClaudeSessionOptions options) : AgentSession(options)
{
    public new ClaudeSessionOptions Options => (ClaudeSessionOptions)base.Options;

    protected override string AgentName => "claude";
    protected override string ExecutablePath => Options.ClaudePath;
    protected override IReadOnlyList<string> Arguments() => BuildArgs(Options, SessionId);
    protected override ClaudeEvent? Parse(string line) => StreamJsonParser.Parse(line);
    protected override void SendTurn(string text) => WriteLine(UserLine(text));

    protected override void SendInterrupt() =>
        WriteLine("{\"type\":\"control_request\",\"request_id\":\"" + Guid.NewGuid().ToString("N") + "\",\"request\":{\"subtype\":\"interrupt\"}}");

    protected override void SendAnswer(PermissionRequestEvent request, bool allow, bool always, IReadOnlyDictionary<string, string>? answers) =>
        WriteLine(PermissionResponseLine(request, allow, always, interrupt: Interrupting, answers));

    /// <summary>Answers a pending AskUserQuestion request: allowed, with the picks (question text to label).</summary>
    public void AnswerQuestions(string requestId, IReadOnlyDictionary<string, string> answers) =>
        Answer(requestId, allow: true, always: false, answers);

    /// <summary>Allows the denied tools, restarts with --resume and asks Claude to continue.</summary>
    public void AllowAndRetry(IEnumerable<string> tools)
    {
        var list = tools.ToList();
        UpdateOptions(Options with { AllowedTools = Options.AllowedTools.Concat(list).Distinct().ToList() });
        Send($"Permission granted for: {string.Join(", ", list)}. Please continue.");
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
}
