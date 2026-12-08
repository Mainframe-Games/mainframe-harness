namespace MainframeHarness.Core.Claude;

public enum TranscriptKind { User, Assistant, Thinking, Tool, Plan, Result, System, Error }

public enum ToolStatus { Running, Ok, Error }

public sealed record PlanItem(string Content, string Status);

/// <summary>One row of a session transcript. The session updates it in place while events arrive.</summary>
public sealed class TranscriptItem
{
    public TranscriptKind Kind { get; set; }
    public string Text { get; set; } = "";
    public string? ToolName { get; set; }
    public string? ToolUseId { get; set; }
    public string? ToolSummary { get; set; }
    public ToolStatus ToolStatus { get; set; }
    public string? ToolOutput { get; set; }
    public IReadOnlyList<PlanItem> PlanItems { get; set; } = [];

    /// <summary>A Bash call the model asked to run in the background: it keeps going after the turn.</summary>
    public bool Background { get; set; }

    internal string? MessageId { get; set; }
}
