using System.Text.Json;

namespace MainframeHarness.Core.Claude;

/// <summary>One question of an AskUserQuestion call.</summary>
public sealed record UserQuestion(string Question, string? Header, bool MultiSelect, IReadOnlyList<UserQuestionOption> Options);

/// <summary>One option of a <see cref="UserQuestion"/>: its label is what goes back as the answer.</summary>
public sealed record UserQuestionOption(string Label, string? Description);

/// <summary>
/// AskUserQuestion reaches the harness as a permission request. Its questions are drawn as buttons in place of the Allow
/// bar, and the picks go back through <see cref="ClaudeSession.AnswerQuestions"/> as the tool's "answers" input
/// (question text to label, several labels joined with ", "), which is how the CLI's own prompt answers it.
/// </summary>
public static class UserQuestions
{
    public const string ToolName = "AskUserQuestion";

    /// <summary>The request's questions; empty when it is another tool or its input is not the expected shape.</summary>
    public static IReadOnlyList<UserQuestion> From(PermissionRequestEvent request)
    {
        if (request.ToolName != ToolName || request.Input.ValueKind != JsonValueKind.Object
            || !request.Input.TryGetProperty("questions", out var questions) || questions.ValueKind != JsonValueKind.Array)
            return [];
        var list = new List<UserQuestion>();
        foreach (var q in questions.EnumerateArray())
        {
            if (q.ValueKind != JsonValueKind.Object || Str(q, "question") is not { Length: > 0 } text
                || !q.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array)
                return [];
            var opts = options.EnumerateArray()
                .Where(o => o.ValueKind == JsonValueKind.Object && Str(o, "label") is { Length: > 0 })
                .Select(o => new UserQuestionOption(Str(o, "label")!, Str(o, "description")))
                .ToList();
            if (opts.Count == 0)
                return [];
            var multi = q.TryGetProperty("multiSelect", out var m) && m.ValueKind == JsonValueKind.True;
            list.Add(new UserQuestion(text, Str(q, "header"), multi, opts));
        }

        return list;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
