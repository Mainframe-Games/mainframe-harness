namespace MainframeHarness.Core.Claude;

/// <summary>The memory files Claude Code keeps for a session, from the directories system/init names.</summary>
public static class SessionMemory
{
    /// <summary>The markdown file names directly under <paramref name="dir"/>, sorted; empty when it cannot be read.</summary>
    public static IReadOnlyList<string> Files(string dir)
    {
        if (string.IsNullOrEmpty(dir))
            return [];
        try
        {
            return Directory.EnumerateFiles(dir, "*.md", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }
}
