namespace MainframeHarness.Core.Git;

/// <summary>
/// The worktree a Claude session can work in, the way Claude Desktop makes them: <c>&lt;repo&gt;/.claude/worktrees/&lt;name&gt;</c>
/// on a new branch <c>claude/&lt;name&gt;</c> cut from the repository's HEAD, kept out of git status through
/// <c>.git/info/exclude</c>. Closing the session removes it only when that loses nothing.
/// </summary>
public static class SessionWorktrees
{
    public const string BranchPrefix = "claude/";
    public const string ExcludeLine = "/.claude/worktrees/";

    private static readonly string[] Adjectives =
    [
        "brave", "bright", "calm", "clever", "eager", "fond", "gentle", "happy", "jolly", "keen", "kind", "lively", "lucid",
        "merry", "nimble", "proud", "quiet", "quick", "sharp", "steady", "sunny", "swift", "tidy", "vivid", "wise", "witty",
    ];

    private static readonly string[] Names =
    [
        "babbage", "bohr", "curie", "darwin", "dirac", "euler", "faraday", "fermi", "gauss", "hopper", "hubble", "kepler",
        "lovelace", "maxwell", "meitner", "newton", "noether", "pascal", "planck", "ramanujan", "sagan", "tesla", "turing",
    ];

    /// <summary>The folder that holds a repository's session worktrees.</summary>
    public static string Root(string repo) => Path.Combine(repo, ".claude", "worktrees");

    public static string PathFor(string repo, string name) => Path.Combine(Root(repo), name);

    public static string BranchFor(string name) => BranchPrefix + name;

    /// <summary>True when <paramref name="cwd"/> is a session worktree of <paramref name="repo"/> (directly under its root).</summary>
    public static bool IsSessionWorktree(string repo, string cwd) =>
        string.Equals(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(cwd)), Root(repo), StringComparison.Ordinal);

    /// <summary>A word pair such as <c>swift-noether</c> that <paramref name="taken"/> does not reject; a number follows after 20 tries.</summary>
    public static string NewName(Random random, Func<string, bool> taken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var name = Adjectives[random.Next(Adjectives.Length)] + "-" + Names[random.Next(Names.Length)];
            if (attempt >= 20) name += "-" + attempt;
            if (!taken(name)) return name;
        }
    }

    /// <summary>
    /// Creates the worktree for a new session in <paramref name="repo"/> (the main checkout). Returns its path, or git's
    /// reason when it could not.
    /// </summary>
    public static async Task<(string? Path, string? Error)> CreateAsync(string repo, Random random)
    {
        var git = new GitClient(repo);
        var commonDir = await git.CommonDirAsync().ConfigureAwait(false);
        if (commonDir is null)
            return (null, repo + " is not a git repository");
        try { AddExclude(commonDir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, e.Message); }

        var branches = (await git.BranchesAsync().ConfigureAwait(false)).Where(b => !b.IsRemote).Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        var name = NewName(random, n => branches.Contains(BranchFor(n)) || Directory.Exists(PathFor(repo, n)));
        var path = PathFor(repo, name);
        var r = await git.AddWorktreeAsync(path, BranchFor(name), createBranch: true, startPoint: "HEAD").ConfigureAwait(false);
        return r.Success ? (path, null) : (null, r.Message);
    }

    /// <summary>Adds <see cref="ExcludeLine"/> to the repository's <c>info/exclude</c> once.</summary>
    public static void AddExclude(string commonDir)
    {
        var info = Path.Combine(commonDir, "info");
        var file = Path.Combine(info, "exclude");
        var text = File.Exists(file) ? File.ReadAllText(file) : "";
        if (text.Split('\n').Any(l => l.Trim() == ExcludeLine))
            return;
        Directory.CreateDirectory(info);
        File.AppendAllText(file, (text.Length > 0 && !text.EndsWith('\n') ? "\n" : "") + ExcludeLine + "\n");
    }

    /// <summary>
    /// Removes the session worktree at <paramref name="path"/> and deletes its branch when neither holds work: no changes
    /// or untracked files, and no commit that no other branch has. Null when removed, else why it was kept.
    /// </summary>
    public static async Task<string?> RemoveIfEmptyAsync(string repo, string path)
    {
        if (!Directory.Exists(path))
            return null;
        var branch = BranchFor(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)));
        var tree = new GitClient(path);
        GitStatus status;
        try { status = await tree.StatusAsync().ConfigureAwait(false); }
        catch (InvalidOperationException e) { return e.Message; }

        var changed = status.Entries.Count(e => !e.IsIgnored);
        if (changed > 0)
            return changed == 1 ? "1 changed file" : $"{changed} changed files";
        var unique = await tree.CommitsOnlyOnAsync(branch).ConfigureAwait(false);
        if (unique is null)
            return "git could not compare " + branch + " with the other branches";
        if (unique > 0)
            return unique == 1 ? "1 commit on no other branch" : $"{unique} commits on no other branch";

        var git = new GitClient(repo);
        var removed = await git.RemoveWorktreeAsync(path, force: false).ConfigureAwait(false);
        if (!removed.Success)
            return removed.Message;
        // Safe: every commit of the branch is on another branch.
        var deleted = await git.DeleteBranchAsync(branch, force: true).ConfigureAwait(false);
        return deleted.Success ? null : deleted.Message;
    }
}
