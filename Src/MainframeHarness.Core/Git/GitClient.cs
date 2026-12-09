using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Git;

/// <summary>Runs git in one repository (or linked worktree) through an injected <see cref="ProcessRunner"/>.</summary>
public sealed class GitClient(string repoPath, ProcessRunner? runner = null)
{
    private readonly ProcessRunner _runner = runner ?? ProcessRunner.Default;

    public string RepoPath { get; } = repoPath;

    private Task<ProcessResult> Run(IEnumerable<string> args, string? stdin = null) =>
        _runner.RunAsync("git", args, RepoPath, stdin);

    private Task<ProcessResult> Run(params string[] args) => Run((IEnumerable<string>)args);

    private async Task<GitResult> Do(params string[] args) => GitResult.From(await Run((IEnumerable<string>)args).ConfigureAwait(false));

    private async Task<string> Read(params string[] args)
    {
        var r = await Run((IEnumerable<string>)args).ConfigureAwait(false);
        return r.Success ? r.StdOut : throw new InvalidOperationException($"{r.CommandLine}: {r.Message}");
    }

    // ---- reads ----

    /// <summary>
    /// Writes one blob ("HEAD:a.png", ":a.png" for the index) to <paramref name="outPath"/> with the repository's
    /// filters applied, so a Git LFS pointer arrives as the file it stands for. Null on success, else git's reason.
    /// Bytes go through the raw stream: the text runner would mangle them.
    /// </summary>
    public async Task<string?> SaveBlobAsync(string revPath, string outPath)
    {
        var info = ProcessRunner.CreateStartInfo("git", ["cat-file", "--filters", revPath], RepoPath);
        string why;
        try
        {
            using var process = System.Diagnostics.Process.Start(info);
            if (process is null)
                return "git did not start";
            // Read stderr while the bytes copy: the LFS smudge filter writes there, and a full pipe would hang git.
            var stderr = process.StandardError.ReadToEndAsync();
            await using (var file = File.Create(outPath))
                await process.StandardOutput.BaseStream.CopyToAsync(file).ConfigureAwait(false);
            await process.WaitForExitAsync().ConfigureAwait(false);
            if (process.ExitCode == 0)
                return null;
            why = (await stderr.ConfigureAwait(false)).Trim();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            why = e.Message;
        }

        try { File.Delete(outPath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return why.Length > 0 ? why : $"git could not read {revPath}";
    }

    public async Task<GitStatus> StatusAsync() => GitParsers.ParseStatus(
        await Read("--no-optional-locks", "status", "--porcelain=v2", "--branch", "-z", "--untracked-files=all").ConfigureAwait(false));

    /// <summary>The newest commits in topological order; empty when the repository has no commits yet.</summary>
    public async Task<IReadOnlyList<Commit>> LogAsync(int max = 400, bool allRefs = true)
    {
        var args = new List<string> { "log", "--topo-order", "--decorate=full", $"--max-count={max}", "--format=%x1e" + GitParsers.CommitFormat };
        if (allRefs) args.Add("--all");
        var r = await Run(args).ConfigureAwait(false);
        return r.Success ? GitParsers.ParseLog(r.StdOut) : [];
    }

    public async Task<IReadOnlyList<Branch>> BranchesAsync() => GitParsers.ParseBranches(await Read(
        "for-each-ref", "--format=%(refname)%1f%(HEAD)%1f%(objectname)%1f%(upstream:short)%1f%(upstream:track)", "refs/heads", "refs/remotes").ConfigureAwait(false));

    public async Task<IReadOnlyList<Tag>> TagsAsync() => GitParsers.ParseTags(await Read(
        "for-each-ref", "--sort=-creatordate", "--format=%(refname:short)%1f%(objectname)%1f%(*objectname)", "refs/tags").ConfigureAwait(false));

    public async Task<IReadOnlyList<Remote>> RemotesAsync() => GitParsers.ParseRemotes(await Read("remote", "-v").ConfigureAwait(false));

    public async Task<IReadOnlyList<Worktree>> WorktreesAsync() => GitParsers.ParseWorktrees(await Read("worktree", "list", "--porcelain").ConfigureAwait(false));

    public async Task<IReadOnlyList<Stash>> StashesAsync() => GitParsers.ParseStashes(await Read("stash", "list", "--format=%gd%x1f%gs").ConfigureAwait(false));

    public async Task<IReadOnlyList<Submodule>> SubmodulesAsync()
    {
        var r = await Run("submodule", "status").ConfigureAwait(false);
        return r.Success ? GitParsers.ParseSubmodules(r.StdOut) : [];
    }

    /// <summary>The diff of one file (or all files when <paramref name="path"/> is null) against the index, or the index against HEAD.</summary>
    public async Task<IReadOnlyList<FileDiff>> DiffAsync(string? path, bool staged)
    {
        var args = new List<string> { "-c", "core.quotepath=false", "diff", "--no-color", "--no-ext-diff", "--find-renames" };
        if (staged) args.Add("--cached");
        if (path is not null) { args.Add("--"); args.Add(path); }
        var diffs = DiffParser.Parse(await Read(args.ToArray()).ConfigureAwait(false));
        if (staged || path is null || diffs.Count > 0) return diffs;

        // Nothing tracked changed: the path may be an untracked file (or a folder of them).
        var untracked = (await Run("ls-files", "--others", "--exclude-standard", "-z", "--", path).ConfigureAwait(false)).StdOut
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var list = new List<FileDiff>();
        foreach (var file in untracked)
        {
            // --no-index exits 1 when the files differ.
            var r = await Run("-c", "core.quotepath=false", "diff", "--no-index", "--no-color", "--", "/dev/null", file).ConfigureAwait(false);
            if (r.ExitCode is 0 or 1) list.AddRange(DiffParser.Parse(r.StdOut));
        }

        return list;
    }

    /// <summary>A commit with its message body and its changes (against the first parent for merges).</summary>
    public async Task<CommitDetail?> ShowAsync(string sha)
    {
        var r = await Run("-c", "core.quotepath=false", "show", "-m", "--first-parent", "--patch", "--find-renames", "--no-color",
            "--decorate=full", $"--format={GitParsers.CommitFormat}%x1f%b%x1e", sha).ConfigureAwait(false);
        if (!r.Success) return null;
        var end = r.StdOut.IndexOf(GitParsers.RecordSep);
        if (end < 0) return null;
        var f = r.StdOut[..end].Split(GitParsers.FieldSep);
        if (f.Length < 9) return null;
        return new CommitDetail(GitParsers.ParseCommitFields(f), f[8].Trim(), DiffParser.Parse(r.StdOut[(end + 1)..]));
    }

    public async Task<string?> RemoteWebUrlAsync(string remote = "origin")
    {
        var r = await Run("remote", "get-url", remote).ConfigureAwait(false);
        return r.Success ? GitHubUrls.ToWebUrl(r.StdOut) : null;
    }

    // ---- writes ----

    public async Task<GitResult> StageAsync(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        return list.Count == 0 ? Nothing : await Do(["add", "--", .. list]).ConfigureAwait(false);
    }

    public async Task<GitResult> UnstageAsync(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        if (list.Count == 0) return Nothing;
        if (!(await Run("rev-parse", "--verify", "--quiet", "HEAD").ConfigureAwait(false)).Success)
            return await Do(["rm", "--cached", "-r", "-q", "--", .. list]).ConfigureAwait(false); // unborn HEAD: nothing to restore from
        return await Do(["restore", "--staged", "--", .. list]).ConfigureAwait(false);
    }

    /// <summary>Stages one hunk of an unstaged diff. A new file is first added as intent-to-add so the index knows the path.</summary>
    public async Task<GitResult> StageHunkAsync(FileDiff file, Hunk hunk)
    {
        if (file.Status == 'A')
        {
            var add = await Do("add", "-N", "--", file.Path).ConfigureAwait(false);
            if (!add.Success) return add;
        }

        return GitResult.From(await Run(["apply", "--cached", "--whitespace=nowarn", "-"], PatchBuilder.ForHunk(file, hunk)).ConfigureAwait(false));
    }

    /// <summary>Removes one hunk of a staged diff from the index.</summary>
    public async Task<GitResult> UnstageHunkAsync(FileDiff stagedFile, Hunk hunk) =>
        GitResult.From(await Run(["apply", "--cached", "--reverse", "--whitespace=nowarn", "-"], PatchBuilder.ForHunk(stagedFile, hunk)).ConfigureAwait(false));

    /// <summary>
    /// DESTRUCTIVE: throws away work tree changes of tracked files (restored from the index) and deletes untracked files.
    /// Nothing can bring them back.
    /// </summary>
    public async Task<GitResult> DiscardAsync(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        if (list.Count == 0) return Nothing;
        var untracked = (await Run(["ls-files", "--others", "--exclude-standard", "-z", "--", .. list]).ConfigureAwait(false)).StdOut
            .Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var root = Path.GetFullPath(RepoPath);
        foreach (var rel in untracked)
        {
            var full = Path.GetFullPath(Path.Combine(root, rel));
            if (!full.StartsWith(root, StringComparison.Ordinal)) return new GitResult(false, "", $"Refusing to delete outside the repository: {rel}", "delete " + rel);
            File.Delete(full);
        }

        var tracked = list.Where(p => !untracked.Any(u => u == p || u.StartsWith(p.TrimEnd('/') + "/", StringComparison.Ordinal))).ToList();
        return tracked.Count == 0 ? new GitResult(true, "", "", "delete untracked") : await Do(["restore", "--", .. tracked]).ConfigureAwait(false);
    }

    public Task<GitResult> CommitAsync(string message, bool amend = false)
    {
        var args = new List<string> { "commit" };
        if (amend) args.Add("--amend");
        if (string.IsNullOrWhiteSpace(message)) args.Add("--no-edit");
        else { args.Add("-m"); args.Add(message); }
        return Do(args.ToArray());
    }

    /// <summary>Pushes the current branch; sets origin/&lt;branch&gt; as upstream when there is none. Never forces.</summary>
    public async Task<GitResult> PushAsync()
    {
        if ((await Run("rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{u}").ConfigureAwait(false)).Success)
            return await Do("push").ConfigureAwait(false);
        var branch = (await Run("rev-parse", "--abbrev-ref", "HEAD").ConfigureAwait(false)).StdOut.Trim();
        return await Do("push", "--set-upstream", "origin", branch).ConfigureAwait(false);
    }

    public Task<GitResult> PullAsync() => Do("pull", "--rebase", "--autostash");

    public Task<GitResult> FetchAsync() => Do("fetch", "--all", "--prune");

    public Task<GitResult> CheckoutAsync(string branch) => Do("checkout", branch);

    public Task<GitResult> CreateBranchAsync(string name, string? startPoint, bool checkout)
    {
        var args = checkout ? new List<string> { "checkout", "-b", name } : ["branch", name];
        if (startPoint is not null) args.Add(startPoint);
        return Do(args.ToArray());
    }

    public Task<GitResult> DeleteBranchAsync(string name, bool force) => Do("branch", force ? "-D" : "-d", name);

    public Task<GitResult> AddWorktreeAsync(string path, string branch, bool createBranch, string? startPoint)
    {
        var args = new List<string> { "worktree", "add" };
        if (createBranch) { args.Add("-b"); args.Add(branch); }
        args.Add(path);
        if (!createBranch) args.Add(branch);
        else if (startPoint is not null) args.Add(startPoint);
        return Do(args.ToArray());
    }

    /// <summary>The repository's shared git folder (the main <c>.git</c>, also from a linked worktree); null when not a repository.</summary>
    public async Task<string?> CommonDirAsync()
    {
        var r = await Run("rev-parse", "--path-format=absolute", "--git-common-dir").ConfigureAwait(false);
        return r.Success ? r.StdOut.Trim() : null;
    }

    /// <summary>
    /// How many commits of HEAD and <paramref name="branch"/> no other local branch or remote-tracking branch holds: the
    /// work deleting <paramref name="branch"/> would lose. Null when git cannot tell (no such branch).
    /// </summary>
    public async Task<int?> CommitsOnlyOnAsync(string branch)
    {
        var r = await Run("rev-list", "--count", "HEAD", "refs/heads/" + branch, "--not", "--exclude=" + branch, "--branches", "--remotes").ConfigureAwait(false);
        return r.Success && int.TryParse(r.StdOut.Trim(), out var n) ? n : null;
    }

    public Task<GitResult> RemoveWorktreeAsync(string path, bool force) =>
        force ? Do("worktree", "remove", "--force", path) : Do("worktree", "remove", path);

    public Task<GitResult> StashPushAsync(string? message, bool includeUntracked)
    {
        var args = new List<string> { "stash", "push" };
        if (includeUntracked) args.Add("--include-untracked");
        if (!string.IsNullOrWhiteSpace(message)) { args.Add("-m"); args.Add(message); }
        return Do(args.ToArray());
    }

    public Task<GitResult> StashApplyAsync(int index, bool pop) => Do("stash", pop ? "pop" : "apply", $"stash@{{{index}}}");

    public Task<GitResult> StashDropAsync(int index) => Do("stash", "drop", $"stash@{{{index}}}");

    private static GitResult Nothing { get; } = new(true, "", "", "");
}
