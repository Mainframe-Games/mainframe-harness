namespace MainframeHarness.Core.Docs;

/// <summary>A document or a folder of documents the harness shows.</summary>
public sealed record DocLink(string Title, string Path, bool IsFolder);

/// <summary>Finds a project's documents.</summary>
public static class ProjectDocs
{
    // Front matter key, display title; a value that is a folder is listed with ListFolder.
    private static readonly (string Key, string Title)[] WorkflowKeys =
    [
        ("state", "State"), ("milestones", "Milestones"), ("decisions", "Decisions"),
        ("proposals", "Proposals"), ("plans", "Plans"), ("logs", "Logs"),
    ];

    /// <summary>
    /// The pinned documents: the paths named in <c>.agents/workflow.md</c> front matter, then AGENTS.md, README.md,
    /// CLAUDE.md and <c>docs/</c> at the root. Only paths that exist.
    /// </summary>
    public static IReadOnlyList<DocLink> Find(string projectPath)
    {
        var result = new List<DocLink>();
        var workflow = Path.Combine(projectPath, ".agents", "workflow.md");
        if (File.Exists(workflow))
        {
            var settings = FrontMatter.Parse(FrontMatter.SplitLines(File.ReadAllText(workflow)), out _);
            foreach (var (key, title) in WorkflowKeys)
                if (settings.TryGetValue(key, out var rel) && rel.Length > 0)
                    AddIfExists(Path.GetFullPath(Path.Combine(projectPath, rel)), title);
        }

        foreach (var name in new[] { "AGENTS.md", "README.md", "CLAUDE.md" })
            AddIfExists(Path.Combine(projectPath, name), name);
        AddIfExists(Path.Combine(projectPath, "docs"), "docs");
        return result;

        void AddIfExists(string path, string title)
        {
            var isDir = Directory.Exists(path);
            if ((isDir || File.Exists(path)) && result.All(r => r.Path != path))
                result.Add(new DocLink(title, path, isDir));
        }
    }

    /// <summary>
    /// The markdown files directly in <paramref name="folder"/>, sorted descending by file name (the newest numbered ADR
    /// first), titled by their first <c>#</c> heading, else the file name.
    /// </summary>
    public static IReadOnlyList<DocLink> ListFolder(string folder)
    {
        if (!Directory.Exists(folder))
            return [];
        return Directory.EnumerateFiles(folder, "*.md")
            .OrderByDescending(p => Path.GetFileName(p), StringComparer.Ordinal)
            .Select(p => new DocLink(ReadTitle(p) ?? Path.GetFileNameWithoutExtension(p), p, false))
            .ToList();
    }

    /// <summary>The text of the first <c>#</c> heading outside front matter and code fences, or null.</summary>
    public static string? ReadTitle(string file)
    {
        try
        {
            var fence = false;
            foreach (var line in File.ReadLines(file).Take(200))
            {
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
                    fence = !fence;
                else if (!fence && line.StartsWith("# ", StringComparison.Ordinal))
                    return line[2..].Trim();
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return null;
    }
}
