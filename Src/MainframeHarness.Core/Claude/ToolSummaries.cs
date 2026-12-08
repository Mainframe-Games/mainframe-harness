using System.Text.Json;

namespace MainframeHarness.Core.Claude;

/// <summary>One-line descriptions of tool calls: "Bash  just test", "Edit  src/x.cs".</summary>
public static class ToolSummaries
{
    private const int MaxLength = 140;

    public static string Describe(string toolName, JsonElement input)
    {
        var arg = toolName switch
        {
            "Bash" => First(Get(input, "command")),
            "Read" or "Edit" or "MultiEdit" or "Write" or "NotebookEdit" => Get(input, "file_path") ?? Get(input, "notebook_path"),
            "Glob" or "Grep" => Get(input, "pattern"),
            "WebFetch" => Get(input, "url"),
            "WebSearch" => Get(input, "query"),
            "Task" or "Agent" => Get(input, "description") ?? Get(input, "prompt"),
            "TodoWrite" => input.ValueKind == JsonValueKind.Object && input.TryGetProperty("todos", out var t) && t.ValueKind == JsonValueKind.Array
                ? $"{t.GetArrayLength()} items" : null,
            "TaskCreate" => Get(input, "subject"),
            _ => FirstString(input),
        };
        arg = arg?.Trim();
        if (string.IsNullOrEmpty(arg))
            return toolName;
        if (arg.Length > MaxLength)
            arg = arg[..MaxLength] + "…";
        return $"{toolName}  {arg}";
    }

    private static string? Get(JsonElement input, string name) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? First(string? s) => s?.Split('\n', 2)[0];

    private static string? FirstString(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var p in input.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.String)
                return First(p.Value.GetString());
        return null;
    }
}
