using System.Text.RegularExpressions;

namespace MainframeHarness.Core.Claude;

/// <summary>
/// The answers an assistant message offers, so the UI can put them on buttons. Claude Code's -p mode has no tool for
/// asking a question, so this reads the message: a bulleted or numbered list of bold labels is a menu, and a short
/// closed question is yes or no. Anything else gets no buttons and is typed, which is the honest default.
/// </summary>
public static partial class AnswerOptions
{
    private const int MaxOptions = 5;

    public static IReadOnlyList<string> From(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];
        var lines = text.Split('\n');
        var question = lines.LastOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
        if (!question.Contains('?', StringComparison.Ordinal))
            return [];

        var options = new List<string>();
        foreach (var line in lines)
        {
            if (ListedBoldLabel().Match(line) is not { Success: true } m)
                continue;
            var label = Clean(m.Groups[1].Value);
            if (label.Length > 0 && !options.Contains(label, StringComparer.OrdinalIgnoreCase))
                options.Add(label);
        }

        if (options.Count >= 2)
            return options.Take(MaxOptions).ToList();
        return IsClosed(question) ? ["Yes", "No"] : [];
    }

    /// <summary>A label loses its trailing colon, its parenthetical aside ("A (my pick)") and its code ticks.</summary>
    private static string Clean(string label)
    {
        label = label.Replace("`", "", StringComparison.Ordinal).Trim().TrimEnd(':', '.', '—', '-').Trim();
        return Parenthetical().Replace(label, "").Trim();
    }

    /// <summary>A short question starting with an auxiliary takes yes or no; a long or open one does not.</summary>
    private static bool IsClosed(string question)
    {
        var start = question.TrimStart('*', '#', '-', ' ', '>');
        var cut = start.IndexOf('?', StringComparison.Ordinal);
        if (cut >= 0)
            start = start[..cut];
        if (start.Length > 80)
            return false;
        var first = start.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return Auxiliaries.Contains(first.Trim(',', '.', '*', '"'));
    }

    private static readonly HashSet<string> Auxiliaries = new(StringComparer.OrdinalIgnoreCase)
    {
        "do", "does", "did", "is", "are", "was", "were", "can", "could", "should", "shall",
        "would", "will", "have", "has", "had", "may", "might", "am", "want", "ready", "ok", "okay",
    };

    // A list item whose first thing is a bold run: "- **A (my pick):** …", "1. **Merge first** — …".
    [GeneratedRegex(@"^\s*(?:[-*+]|\d+[.)])\s+\*\*(.+?)\*\*")]
    private static partial Regex ListedBoldLabel();

    [GeneratedRegex(@"\s*\([^)]*\)\s*$")]
    private static partial Regex Parenthetical();
}
