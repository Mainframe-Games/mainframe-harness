namespace MainframeHarness.Core.Projects;

/// <summary>A folder the harness lists: a Git repository under a root, or any folder opened directly.</summary>
public sealed record ProjectInfo(string Name, string Path, bool HasWorkflow, bool HasJustfile);

/// <summary>Finds the projects under the configured roots.</summary>
public static class ProjectScanner
{
    private static readonly string[] JustfileNames = ["justfile", "Justfile", ".justfile"];

    /// <summary>
    /// The folders directly under each root that hold a <c>.git</c> (folder or file, so worktrees count), sorted by name,
    /// without duplicates and without <paramref name="hiddenPaths"/>. A root that is a repo itself is included too.
    /// </summary>
    public static IReadOnlyList<ProjectInfo> Scan(IEnumerable<string> roots, IReadOnlySet<string> hiddenPaths)
    {
        var found = new Dictionary<string, ProjectInfo>(StringComparer.Ordinal);
        foreach (var root in roots)
        {
            string full;
            try { full = System.IO.Path.GetFullPath(root).TrimEnd('/', '\\'); }
            catch (ArgumentException) { continue; }
            if (!Directory.Exists(full))
                continue;
            Add(full);
            IEnumerable<string> children;
            try { children = Directory.EnumerateDirectories(full).ToList(); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            foreach (var child in children)
                Add(child);
        }

        return found.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Path, StringComparer.Ordinal).ToList();

        void Add(string dir)
        {
            if (found.ContainsKey(dir) || hiddenPaths.Contains(dir) || !IsRepo(dir))
                return;
            found[dir] = Describe(dir);
        }
    }

    /// <summary>
    /// The projects under <paramref name="roots"/> plus the folders opened directly (<paramref name="folders"/>, Git or
    /// not, skipped when missing), sorted by name and without duplicates or <paramref name="hiddenPaths"/>.
    /// </summary>
    public static IReadOnlyList<ProjectInfo> Scan(IEnumerable<string> roots, IEnumerable<string> folders, IReadOnlySet<string> hiddenPaths)
    {
        var all = Scan(roots, hiddenPaths).ToDictionary(p => p.Path, StringComparer.Ordinal);
        foreach (var folder in folders)
        {
            string full;
            try { full = System.IO.Path.GetFullPath(folder).TrimEnd('/', '\\'); }
            catch (ArgumentException) { continue; }
            if (full.Length > 0 && Directory.Exists(full) && !hiddenPaths.Contains(full))
                all.TryAdd(full, Describe(full));
        }

        return all.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Path, StringComparer.Ordinal).ToList();
    }

    /// <summary>The project for one folder (it need not be a Git repository).</summary>
    public static ProjectInfo Describe(string dir) => new(System.IO.Path.GetFileName(dir.TrimEnd('/', '\\')), dir,
        File.Exists(System.IO.Path.Combine(dir, ".agents", "workflow.md")),
        JustfileNames.Any(n => File.Exists(System.IO.Path.Combine(dir, n))));

    /// <summary>True when the folder holds a <c>.git</c> folder or file (a worktree).</summary>
    public static bool IsRepo(string dir)
    {
        var git = System.IO.Path.Combine(dir, ".git");
        return Directory.Exists(git) || File.Exists(git);
    }

    /// <summary>
    /// For a linked worktree (its <c>.git</c> is a file reading <c>gitdir: &lt;repo&gt;/.git/worktrees/&lt;name&gt;</c>) the
    /// path of the main checkout; null for a normal repo or a non-repo.
    /// </summary>
    public static string? WorktreeOwner(string path)
    {
        var git = System.IO.Path.Combine(path, ".git");
        if (!File.Exists(git))
            return null;
        try
        {
            var line = File.ReadLines(git).FirstOrDefault(l => l.StartsWith("gitdir:", StringComparison.Ordinal));
            if (line is null)
                return null;
            var dir = line["gitdir:".Length..].Trim().Replace('\\', '/');
            var at = dir.IndexOf("/.git/worktrees/", StringComparison.Ordinal);
            return at > 0 ? dir[..at] : null;
        }
        catch (IOException) { return null; }
    }
}
