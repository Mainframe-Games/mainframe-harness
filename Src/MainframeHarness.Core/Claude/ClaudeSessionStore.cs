namespace MainframeHarness.Core.Claude;

public sealed record StoredSession(string Id, string Title, DateTimeOffset LastWrite, string Path);

/// <summary>Reads the sessions Claude Code keeps in ~/.claude/projects/&lt;encoded cwd&gt;/&lt;id&gt;.jsonl.</summary>
public static class ClaudeSessionStore
{
    private const int TitleScanLines = 60;

    /// <summary>Root of all stored projects; tests point it at a temp folder.</summary>
    internal static string Root { get; set; } =
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");

    /// <summary>Every character that is not a letter or digit becomes '-' ("/a/b.c" is "-a-b-c", "/.claude" is "--claude").</summary>
    public static string ProjectFolder(string workingDirectory)
    {
        var full = workingDirectory.Length > 1 ? workingDirectory.TrimEnd('/', '\\') : workingDirectory;
        return string.Create(full.Length, full, static (span, s) =>
        {
            for (var i = 0; i < s.Length; i++)
                span[i] = char.IsAsciiLetterOrDigit(s[i]) ? s[i] : '-';
        });
    }

    public static IReadOnlyList<StoredSession> List(string workingDirectory, int max = 30)
    {
        var dir = System.IO.Path.Combine(Root, ProjectFolder(workingDirectory));
        if (!Directory.Exists(dir))
            return [];
        var result = new List<StoredSession>();
        try
        {
            foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*.jsonl").OrderByDescending(f => f.LastWriteTimeUtc).Take(max * 2))
            {
                if (result.Count >= max)
                    break;
                try
                {
                    result.Add(new StoredSession(System.IO.Path.GetFileNameWithoutExtension(file.Name), Title(file.FullName),
                        new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero), file.FullName));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }

        return result;
    }

    public static IReadOnlyList<TranscriptItem> LoadTranscript(string path, int maxItems = 400)
    {
        var builder = new TranscriptBuilder();
        try
        {
            foreach (var line in File.ReadLines(path))
            {
                switch (StreamJsonParser.Parse(line))
                {
                    case UserEvent u: builder.ApplyStoredUser(u); break;
                    case AssistantEvent a: builder.Apply(a); break;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }

        // Tool results arrive after their tool, so trim only at the end: keep the newest items.
        var items = builder.Items;
        return items.Count > maxItems ? items.GetRange(items.Count - maxItems, maxItems) : items;
    }

    private static string Title(string path)
    {
        foreach (var line in File.ReadLines(path).Take(TitleScanLines))
            if (StreamJsonParser.Parse(line) is UserEvent { IsMeta: false, IsSidechain: false } u)
                foreach (var b in u.Blocks)
                    if (b is TextBlock t && !SessionTitles.IsNoise(t.Text))
                        return SessionTitles.Trim(t.Text);
        return "Session " + System.IO.Path.GetFileNameWithoutExtension(path)[..Math.Min(8, System.IO.Path.GetFileNameWithoutExtension(path).Length)];
    }
}
