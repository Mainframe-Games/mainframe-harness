using System.Text.Json;

namespace MainframeHarness.Core.Claude;

/// <summary>One parsed line of Claude Code's stream-json output (or of a stored session .jsonl).</summary>
public abstract record ClaudeEvent;

public abstract record ContentBlock;
public sealed record TextBlock(string Text) : ContentBlock;
public sealed record ThinkingBlock(string Text) : ContentBlock;
public sealed record ToolUseBlock(string Id, string Name, JsonElement Input) : ContentBlock;
public sealed record ToolResultBlock(string ToolUseId, string Content, bool IsError) : ContentBlock;

/// <summary>One MCP server the CLI loaded: status is "connected", "failed" or "needs-auth".</summary>
public sealed record McpServer(string Name, string Status);

/// <summary>What the CLI loaded for this session, from system/init. Lists are empty, never null.</summary>
public sealed record SessionContext(
    string? Cwd, string? PermissionMode, string? OutputStyle, string? Version,
    IReadOnlyList<string> Skills, IReadOnlyList<string> Agents, IReadOnlyList<string> Plugins,
    IReadOnlyList<McpServer> McpServers, IReadOnlyList<string> MemoryPaths);

/// <summary>system/init: the session id, the model, and everything the session was loaded with.</summary>
public sealed record SystemInitEvent(string? SessionId, string? Model, SessionContext Context) : ClaudeEvent;

/// <summary>An assistant message (the CLI sends one event per content block, all with the same message id).</summary>
public sealed record AssistantEvent(string? MessageId, string? Model, IReadOnlyList<ContentBlock> Blocks, bool IsMeta, bool IsSidechain,
    TokenUsage? Usage = null) : ClaudeEvent;

/// <summary>A user message: tool results in a live stream, user text in a stored file.</summary>
public sealed record UserEvent(IReadOnlyList<ContentBlock> Blocks, bool IsMeta, bool IsSidechain) : ClaudeEvent;

public sealed record PermissionDenial(string ToolName, string? ToolUseId);

/// <summary>
/// control_request can_use_tool: the CLI (started with --permission-prompt-tool stdio) waits for an allow or deny.
/// <paramref name="Suggestions"/> is the raw permission_suggestions array, sent back as-is for "always allow".
/// </summary>
public sealed record PermissionRequestEvent(string RequestId, string ToolName, JsonElement Input, string? Description,
    string? ToolUseId, JsonElement Suggestions) : ClaudeEvent
{
    public bool CanAlwaysAllow => Suggestions.ValueKind == JsonValueKind.Array && Suggestions.GetArrayLength() > 0;
}

/// <summary>control_cancel_request: the CLI no longer waits for the answer to that request.</summary>
public sealed record PermissionCancelEvent(string RequestId) : ClaudeEvent;

/// <summary>
/// Tokens, and the model's context window (0 when unknown). On an assistant message these are that one request's;
/// on a result they are the whole turn's API calls added up, which is why the context gauge reads the assistant's.
/// </summary>
public sealed record TokenUsage(long Input, long Output, long CacheRead, long CacheCreation, int ContextWindow)
{
    /// <summary>What the model read for this request: fresh input plus everything it got from the cache.</summary>
    public long ContextTokens => Input + CacheRead + CacheCreation;
}

/// <summary>
/// The end of a turn. <paramref name="NumTurns"/> is 0 on the empty result the CLI sends to acknowledge --resume,
/// which is not a turn ending at all.
/// </summary>
public sealed record ResultEvent(bool IsError, long DurationMs, decimal TotalCostUsd, string? SessionId, string? Text,
    IReadOnlyList<PermissionDenial> PermissionDenials, TokenUsage? Usage = null, IReadOnlyList<string>? Errors = null,
    int NumTurns = 0) : ClaudeEvent;

/// <summary>Raised by the session itself when the child process ends; not a CLI event.</summary>
internal sealed record ProcessExitedEvent(object? Source, int ExitCode, string StderrTail) : ClaudeEvent;

public static class StreamJsonParser
{
    /// <summary>Parses one line. Unknown event types, unusable lines and garbage give null; never throws.</summary>
    public static ClaudeEvent? Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || line[0] != '{')
            return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            return Str(root, "type") switch
            {
                "system" => Str(root, "subtype") == "init"
                    ? new SystemInitEvent(Str(root, "session_id"), Str(root, "model"), ParseContext(root)) : null,
                "assistant" => Message(root, out var m, out var blocks)
                    ? new AssistantEvent(Str(m, "id"), Str(m, "model"), blocks, Flag(root, "isMeta"), Sidechain(root), Tokens(m, 0)) : null,
                "user" => Message(root, out _, out var blocks)
                    ? new UserEvent(blocks, Flag(root, "isMeta"), Sidechain(root)) : null,
                "result" => ParseResult(root),
                "control_request" => ParsePermissionRequest(root),
                "control_cancel_request" => Str(root, "request_id") is { } id ? new PermissionCancelEvent(id) : null,
                _ => null,
            };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            return null;
        }
    }

    private static SessionContext ParseContext(JsonElement root)
    {
        var servers = new List<McpServer>();
        if (root.TryGetProperty("mcp_servers", out var mcp) && mcp.ValueKind == JsonValueKind.Array)
            foreach (var m in mcp.EnumerateArray())
                if (Str(m, "name") is { } name)
                    servers.Add(new McpServer(name, Str(m, "status") ?? "unknown"));
        return new SessionContext(
            Str(root, "cwd"), Str(root, "permissionMode"), Str(root, "output_style"), Str(root, "claude_code_version"),
            StringList(root, "skills"), StringList(root, "agents"), NameList(root, "plugins"), servers,
            ObjectValues(root, "memory_paths"));
    }

    /// <summary>The string items of an array field; empty when it is absent or another kind.</summary>
    private static List<string> StringList(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } s)
                    list.Add(s);
        return list;
    }

    /// <summary>The "name" of each object in an array field (plugins).</summary>
    private static List<string> NameList(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
                if (Str(item, "name") is { } s)
                    list.Add(s);
        return list;
    }

    /// <summary>The string values of an object field (memory_paths maps a kind to a directory).</summary>
    private static List<string> ObjectValues(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.TryGetProperty(name, out var obj) && obj.ValueKind == JsonValueKind.Object)
            foreach (var p in obj.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { } s)
                    list.Add(s);
        return list;
    }

    private static PermissionRequestEvent? ParsePermissionRequest(JsonElement root)
    {
        if (Str(root, "request_id") is not { } id || !root.TryGetProperty("request", out var r)
            || Str(r, "subtype") != "can_use_tool" || Str(r, "tool_name") is not { } tool)
            return null;
        var input = r.TryGetProperty("input", out var i) ? i.Clone() : default;
        var suggestions = r.TryGetProperty("permission_suggestions", out var s) ? s.Clone() : default;
        return new PermissionRequestEvent(id, tool, input, Str(r, "description"), Str(r, "tool_use_id"), suggestions);
    }

    private static ResultEvent ParseResult(JsonElement root)
    {
        var denials = new List<PermissionDenial>();
        if (root.TryGetProperty("permission_denials", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var d in arr.EnumerateArray())
                if (d.ValueKind == JsonValueKind.Object && Str(d, "tool_name") is { } name)
                    denials.Add(new PermissionDenial(name, Str(d, "tool_use_id")));
        var cost = root.TryGetProperty("total_cost_usd", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetDecimal() : 0m;
        var dur = root.TryGetProperty("duration_ms", out var d2) && d2.ValueKind == JsonValueKind.Number ? (long)d2.GetDouble() : 0;
        return new ResultEvent(Flag(root, "is_error"), dur, cost, Str(root, "session_id"), Str(root, "result"), denials,
            ParseUsage(root), StringList(root, "errors"), (int)Num(root, "num_turns"));
    }

    private static TokenUsage? ParseUsage(JsonElement root)
    {
        var window = 0;
        if (root.TryGetProperty("modelUsage", out var models) && models.ValueKind == JsonValueKind.Object)
            foreach (var m in models.EnumerateObject())
                window = Math.Max(window, (int)Num(m.Value, "contextWindow"));
        return Tokens(root, window);
    }

    /// <summary>The "usage" object of an element, if it has one.</summary>
    private static TokenUsage? Tokens(JsonElement e, int window)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object)
            return null;
        return new TokenUsage(Num(u, "input_tokens"), Num(u, "output_tokens"), Num(u, "cache_read_input_tokens"),
            Num(u, "cache_creation_input_tokens"), window);
    }

    private static long Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? (long)v.GetDouble() : 0;

    private static bool Message(JsonElement root, out JsonElement message, out IReadOnlyList<ContentBlock> blocks)
    {
        blocks = [];
        message = default;
        if (!root.TryGetProperty("message", out message) || message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("content", out var content))
            return false;
        var list = new List<ContentBlock>();
        if (content.ValueKind == JsonValueKind.String)
            list.Add(new TextBlock(content.GetString() ?? ""));
        else if (content.ValueKind == JsonValueKind.Array)
            foreach (var b in content.EnumerateArray())
                if (Block(b) is { } block)
                    list.Add(block);
        blocks = list;
        return true;
    }

    private static ContentBlock? Block(JsonElement b)
    {
        if (b.ValueKind != JsonValueKind.Object)
            return null;
        switch (Str(b, "type"))
        {
            case "text": return new TextBlock(Str(b, "text") ?? "");
            case "thinking": return new ThinkingBlock(Str(b, "thinking") ?? "");
            case "tool_use":
                var input = b.TryGetProperty("input", out var i) ? i.Clone() : default;
                return new ToolUseBlock(Str(b, "id") ?? "", Str(b, "name") ?? "", input);
            case "tool_result":
                return new ToolResultBlock(Str(b, "tool_use_id") ?? "", ResultText(b), Flag(b, "is_error"));
            default: return null;
        }
    }

    // tool_result content is a string or an array of {type:text,text} blocks.
    private static string ResultText(JsonElement b)
    {
        if (!b.TryGetProperty("content", out var c))
            return "";
        if (c.ValueKind == JsonValueKind.String)
            return c.GetString() ?? "";
        if (c.ValueKind != JsonValueKind.Array)
            return "";
        return string.Join("\n", c.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && Str(x, "type") == "text")
            .Select(x => Str(x, "text") ?? ""));
    }

    private static bool Sidechain(JsonElement root) =>
        Flag(root, "isSidechain") || (root.TryGetProperty("parent_tool_use_id", out var p) && p.ValueKind == JsonValueKind.String);

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Flag(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
