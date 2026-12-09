using System.Text.Json;

namespace MainframeHarness.Core.Claude;

/// <summary>Turns events into <see cref="TranscriptItem"/>s: text appends to the open assistant item, tool results find their tool.</summary>
internal sealed class TranscriptBuilder
{
    private const int MaxOutput = 4000;
    private readonly List<TranscriptItem> items = [];
    private readonly Dictionary<string, TranscriptItem> tools = [];

    public List<TranscriptItem> Items => items;

    public TranscriptItem Add(TranscriptKind kind, string text)
    {
        var item = new TranscriptItem { Kind = kind, Text = text };
        items.Add(item);
        return item;
    }

    /// <summary>Applies an assistant or user event; false when nothing changed.</summary>
    public bool Apply(ClaudeEvent ev)
    {
        var changed = false;
        switch (ev)
        {
            case AssistantEvent { IsSidechain: false, IsMeta: false } a:
                foreach (var b in a.Blocks)
                    changed |= ApplyAssistantBlock(a.MessageId, b);
                break;
            case UserEvent { IsSidechain: false, IsMeta: false } u:
                foreach (var b in u.Blocks)
                    if (b is ToolResultBlock r && tools.TryGetValue(r.ToolUseId, out var tool))
                    {
                        tool.ToolStatus = r.IsError ? ToolStatus.Error : ToolStatus.Ok;
                        tool.ToolOutput = r.Content.Length > MaxOutput ? r.Content[..MaxOutput] + "…" : r.Content;
                        changed = true;
                    }
                break;
        }

        return changed;
    }

    /// <summary>Stored files carry user text too (live streams do not).</summary>
    public bool ApplyStoredUser(UserEvent u)
    {
        if (u.IsMeta || u.IsSidechain)
            return false;
        var changed = Apply(u);
        foreach (var b in u.Blocks)
            if (b is TextBlock t && !SessionTitles.IsNoise(t.Text))
            {
                Add(TranscriptKind.User, t.Text);
                changed = true;
            }

        return changed;
    }

    private bool ApplyAssistantBlock(string? messageId, ContentBlock block)
    {
        switch (block)
        {
            case TextBlock { Text.Length: > 0 } t:
                if (items.Count > 0 && items[^1] is { Kind: TranscriptKind.Assistant } open && messageId is not null && open.MessageId == messageId)
                    open.Text += t.Text;
                else
                    Add(TranscriptKind.Assistant, t.Text).MessageId = messageId;
                return true;
            case ThinkingBlock { Text.Length: > 0 } th:
                Add(TranscriptKind.Thinking, th.Text);
                return true;
            case ToolUseBlock { Name: "TodoWrite" } tu:
                var plan = items.FirstOrDefault(i => i.Kind == TranscriptKind.Plan) ?? Add(TranscriptKind.Plan, "Plan");
                plan.ToolUseId = tu.Id;
                plan.ToolName = tu.Name;
                plan.PlanItems = Todos(tu.Input);
                return true;
            case ToolUseBlock tu:
                var item = Add(TranscriptKind.Tool, tu.Name);
                item.ToolName = tu.Name;
                item.ToolUseId = tu.Id;
                item.ToolSummary = ToolSummaries.Describe(tu.Name, tu.Input);
                item.ToolStatus = ToolStatus.Running;
                item.Background = tu.Name == "Bash" && tu.Input.ValueKind == JsonValueKind.Object
                    && tu.Input.TryGetProperty("run_in_background", out var bg) && bg.ValueKind == JsonValueKind.True;
                if (tu.Id.Length > 0)
                    tools[tu.Id] = item;
                return true;
            default:
                return false;
        }
    }

    private static List<PlanItem> Todos(JsonElement input)
    {
        var list = new List<PlanItem>();
        if (input.ValueKind == JsonValueKind.Object && input.TryGetProperty("todos", out var todos) && todos.ValueKind == JsonValueKind.Array)
            foreach (var t in todos.EnumerateArray())
                if (t.ValueKind == JsonValueKind.Object)
                    list.Add(new PlanItem(Str(t, "content") ?? "", Str(t, "status") ?? "pending"));
        return list;
    }

    private static string? Str(JsonElement e, string n) =>
        e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

internal static class SessionTitles
{
    /// <summary>Command wrappers, hook output and reminders that are not something the user typed.</summary>
    public static bool IsNoise(string text)
    {
        var t = text.TrimStart();
        return t.Length == 0 || t[0] == '<' || t.StartsWith("Caveat:", StringComparison.Ordinal);
    }

    public static string Trim(string text, int max = 60)
    {
        var line = text.Trim().Split('\n', 2)[0].Trim();
        return line.Length > max ? line[..max].TrimEnd() + "…" : line;
    }
}
