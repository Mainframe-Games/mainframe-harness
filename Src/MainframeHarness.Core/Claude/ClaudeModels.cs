using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MainframeHarness.Core.Claude;

/// <summary>
/// Which model Claude Code runs when none is chosen, and model names for people: "claude-opus-5-5" is "Opus 5.5",
/// "fable[1m]" is "Fable (1M)".
/// </summary>
public static partial class ClaudeModels
{
    private static string ClaudeDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");

    /// <summary>The CLI's own default: $ANTHROPIC_MODEL, else "model" in ~/.claude/settings.json; null when neither is set.</summary>
    public static string? ConfiguredDefault(string? claudeDir = null)
    {
        if (Environment.GetEnvironmentVariable("ANTHROPIC_MODEL") is { Length: > 0 } env)
            return env;
        var path = Path.Combine(claudeDir ?? ClaudeDir, "settings.json");
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("model", out var m) && m.GetString() is { Length: > 0 } model ? model : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// The model of the newest assistant message in Claude Code's session store, of <paramref name="family"/> ("fable")
    /// when given; null when there is none.
    /// </summary>
    public static string? LastUsed(string? projectsDir = null, string? family = null)
    {
        var dir = projectsDir ?? Path.Combine(ClaudeDir, "projects");
        if (!Directory.Exists(dir)) return null;
        var newest = new DirectoryInfo(dir).EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
            .OrderByDescending(f => f.LastWriteTimeUtc).Take(5);
        foreach (var file in newest)
        {
            try
            {
                using var s = file.OpenRead();
                s.Seek(Math.Max(0, s.Length - 256 * 1024), SeekOrigin.Begin);
                var tail = new StreamReader(s).ReadToEnd();
                var matches = ModelField().Matches(tail).Select(m => m.Groups[1].Value)
                    .Where(id => family is null || id.StartsWith($"claude-{family}-", StringComparison.Ordinal)).ToList();
                if (matches.Count > 0) return matches[^1];
            }
            catch (IOException)
            {
            }
        }

        return null;
    }

    /// <summary>
    /// The full id an alias stands for ("fable[1m]" → "claude-fable-5-2[1m]"), from the newest stored session of that
    /// family; the alias itself when there is none.
    /// </summary>
    public static string Resolve(string model, string? projectsDir = null)
    {
        if (model.StartsWith("claude-", StringComparison.Ordinal)) return model;
        var suffix = ContextSuffix().Match(model) is { Success: true } c ? model[c.Index..] : "";
        var family = model[..(model.Length - suffix.Length)].ToLowerInvariant();
        return LastUsed(projectsDir, family) is { } id ? ContextSuffix().Replace(id, "") + suffix : model;
    }

    /// <summary>"claude-opus-5-5" → "Opus 5.5", "claude-haiku-4-5-20251001" → "Haiku 4.5", "fable[1m]" → "Fable (1M)".</summary>
    public static string DisplayName(string model)
    {
        var context = "";
        if (ContextSuffix().Match(model) is { Success: true } c)
        {
            context = $" ({c.Groups[1].Value.ToUpperInvariant()})";
            model = model[..c.Index];
        }

        var m = VersionedId().Match(model);
        if (m.Success)
            return $"{Title(m.Groups[1].Value)} {m.Groups[2].Value}.{m.Groups[3].Value}{context}";
        return (model.StartsWith("claude-", StringComparison.Ordinal) || model.Contains('-', StringComparison.Ordinal) ? model : Title(model)) + context;
    }

    private static string Title(string s) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s);

    [GeneratedRegex(@"""model""\s*:\s*""(claude-[^""]+)""")]
    private static partial Regex ModelField();

    [GeneratedRegex(@"\[(\d+[km])\]$", RegexOptions.IgnoreCase)]
    private static partial Regex ContextSuffix();

    [GeneratedRegex(@"^claude-([a-z]+)-(\d+)-(\d+)")]
    private static partial Regex VersionedId();
}
