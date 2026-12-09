using System.Text;

namespace MainframeHarness.Core.Claude;

/// <summary>A transcript as plain text: what the copy view shows, since RmlUi only selects text inside a text box.</summary>
public static class TranscriptText
{
    public static string Plain(IReadOnlyList<TranscriptItem> items)
    {
        var sb = new StringBuilder();
        foreach (var item in items)
        {
            if (sb.Length > 0)
                sb.Append('\n');
            switch (item.Kind)
            {
                case TranscriptKind.Tool:
                    sb.Append("· ").Append(item.ToolSummary ?? item.ToolName ?? "").Append('\n');
                    break;
                case TranscriptKind.Plan:
                    sb.Append("Plan\n");
                    foreach (var step in item.PlanItems)
                        sb.Append(step.Status == "completed" ? "- [x] " : "- [ ] ").Append(step.Content).Append('\n');
                    break;
                default:
                    if (Speaker(item.Kind) is { } speaker)
                        sb.Append(speaker).Append('\n');
                    sb.Append(item.Text.TrimEnd()).Append('\n');
                    break;
            }
        }

        return sb.ToString();
    }

    private static string? Speaker(TranscriptKind kind) => kind switch
    {
        TranscriptKind.User => "You",
        TranscriptKind.Assistant => "Claude",
        TranscriptKind.Thinking => "Thinking",
        TranscriptKind.Error => "Error",
        _ => null,
    };
}
