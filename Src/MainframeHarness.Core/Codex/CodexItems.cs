using System.Text.Json;
using System.Text.Json.Nodes;
using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Codex;

/// <summary>
/// Codex's thread items as the events the transcript is built from, under the tool names Claude Code uses, so a
/// command or an edit looks the same whoever ran it. One per process: it remembers what has been shown already.
/// </summary>
internal sealed class CodexItems
{
    private readonly HashSet<string> shown = [];

    /// <summary>A piece of an answer while it is being written.</summary>
    public ClaudeEvent Delta(string itemId, string text)
    {
        shown.Add(itemId);
        return Assistant(itemId, new TextBlock(text));
    }

    /// <summary>item/started: a tool call shows as running from here.</summary>
    public ClaudeEvent? Started(JsonElement item)
    {
        if (item.Str("id") is not { } id || Tool(item) is not { } tool || !shown.Add(id))
            return null;
        return Assistant(id, new ToolUseBlock(id, tool.Name, tool.Input));
    }

    /// <summary>item/completed: the whole of a text that was not streamed, or a tool call's result.</summary>
    public IEnumerable<ClaudeEvent> Completed(JsonElement item)
    {
        if (item.Str("id") is not { } id)
            yield break;
        switch (item.Str("type"))
        {
            case "agentMessage" or "plan":
                if (shown.Add(id) && item.Str("text") is { Length: > 0 } text)
                    yield return Assistant(id, new TextBlock(text));
                break;
            case "reasoning":
                var summary = string.Join("\n\n", Strings(item, "summary"));
                if (summary.Length > 0)
                    yield return Assistant(id, new ThinkingBlock(summary));
                break;
            default:
                if (Tool(item) is null)
                    break;
                if (Started(item) is { } started)
                    yield return started;
                yield return new UserEvent([new ToolResultBlock(id, Output(item), item.Str("status") is "failed" or "declined")], false, false);
                break;
        }
    }

    /// <summary>A stored thread's items, oldest first, as transcript rows.</summary>
    public static IReadOnlyList<TranscriptItem> Transcript(IEnumerable<JsonElement> items)
    {
        var builder = new TranscriptBuilder();
        var translate = new CodexItems();
        foreach (var item in items)
        {
            if (item.Str("type") == "userMessage")
            {
                foreach (var part in item.Each("content"))
                    if (part.Str("type") == "text" && part.Str("text") is { Length: > 0 } text)
                        builder.Add(TranscriptKind.User, text);
                continue;
            }

            foreach (var ev in translate.Completed(item))
                builder.Apply(ev);
        }

        return builder.Items;
    }

    /// <summary>turn/plan/updated, as the list Claude Code's TodoWrite keeps.</summary>
    public static ClaudeEvent Plan(JsonElement parameters)
    {
        var todos = new JsonArray();
        foreach (var step in parameters.Each("plan"))
            todos.Add(new JsonObject
            {
                ["content"] = step.Str("step") ?? "",
                ["status"] = step.Str("status") == "inProgress" ? "in_progress" : step.Str("status") ?? "pending",
            });
        return Assistant(null, new ToolUseBlock("", "TodoWrite", CodexJson.Element(new JsonObject { ["todos"] = todos })));
    }

    /// <summary>The paths of a fileChange item, for its line and for the prompt that asks about it.</summary>
    public static string Paths(JsonElement item) =>
        string.Join(", ", item.Each("changes").Select(c => c.Str("path")).OfType<string>());

    private static AssistantEvent Assistant(string? id, ContentBlock block) => new(id, null, [block], false, false);

    private static (string Name, JsonElement Input)? Tool(JsonElement item) => item.Str("type") switch
    {
        "commandExecution" => ("Bash", Input("command", Command(item))),
        "fileChange" => ("Edit", Input("file_path", Paths(item))),
        "webSearch" => ("WebSearch", Input("query", item.Str("query") ?? "")),
        "imageView" => ("Read", Input("file_path", item.Str("path") ?? "")),
        "collabAgentToolCall" => ("Agent", Input("prompt", item.Str("prompt") ?? item.Str("tool") ?? "")),
        "mcpToolCall" => ($"{item.Str("server")}.{item.Str("tool")}", item.Get("arguments") ?? default),
        _ => null,
    };

    /// <summary>What was typed, without the "/bin/zsh -lc" Codex wraps around it, when it is a single command.</summary>
    private static string Command(JsonElement item)
    {
        var actions = item.Each("commandActions").Select(a => a.Str("command")).ToList();
        return actions is [{ Length: > 0 } only] ? only : item.Str("command") ?? "";
    }

    private static string Output(JsonElement item)
    {
        if (item.Str("status") == "declined")
            return "Not allowed.";
        return item.Str("type") switch
        {
            "commandExecution" => item.Str("aggregatedOutput") ?? "",
            "fileChange" => string.Join("\n\n", item.Each("changes").Select(c => $"{c.Str("path")}\n{c.Str("diff")}")),
            "mcpToolCall" => item.Get("error")?.Str("message")
                ?? string.Join('\n', item.Get("result")?.Each("content").Select(c => c.Str("text")).OfType<string>() ?? []),
            _ => "",
        };
    }

    private static IEnumerable<string> Strings(JsonElement e, string name) =>
        e.Each(name).Where(s => s.ValueKind == JsonValueKind.String).Select(s => s.GetString()!);

    private static JsonElement Input(string name, string value) => CodexJson.Element(new JsonObject { [name] = value });
}
