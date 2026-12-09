using MainframeHarness.Core.Git;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Tests.Git;

public sealed class TempRepo : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mfh-git-" + Guid.NewGuid().ToString("N")[..8]);
    public GitClient Git { get; }

    public TempRepo()
    {
        Directory.CreateDirectory(Path);
        Path = System.IO.Path.GetFullPath(Path);
        Git = new GitClient(Path);
        Sh("init", "-q", "-b", "main");
        Sh("config", "user.name", "Test");
        Sh("config", "user.email", "test@example.com");
        Sh("config", "commit.gpgsign", "false");
    }

    public string Sh(params string[] args)
    {
        var r = ProcessRunner.Default.RunAsync("git", args, Path).GetAwaiter().GetResult();
        Assert.True(r.Success, r.CommandLine + ": " + r.Message);
        return r.StdOut;
    }

    public void Write(string rel, string text) => File.WriteAllText(System.IO.Path.Combine(Path, rel), text);

    public void Commit(string message) { Sh("add", "-A"); Sh("commit", "-q", "-m", message); }

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch (IOException) { }
    }
}

public class GitIntegrationTests
{
    [Fact]
    public async Task SaveBlobWritesBytesFromAnyRevision()
    {
        using var repo = new TempRepo();
        byte[] first = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
        File.WriteAllBytes(Path.Combine(repo.Path, "a.png"), first);
        repo.Commit("add a.png");
        File.WriteAllBytes(Path.Combine(repo.Path, "a.png"), [.. first, 9, 9]);

        var outPath = Path.Combine(Path.GetTempPath(), "mfh-blob-" + Guid.NewGuid().ToString("N")[..8]);
        Assert.Null(await repo.Git.SaveBlobAsync("HEAD:a.png", outPath));
        Assert.Equal(first, File.ReadAllBytes(outPath));
        Assert.NotNull(await repo.Git.SaveBlobAsync("HEAD:nope.png", outPath + "2"));
        Assert.False(File.Exists(outPath + "2"));
        File.Delete(outPath);
    }

    private static string Lines(params (int, string)[] changes)
    {
        var l = Enumerable.Range(1, 20).Select(i => "line" + i).ToArray();
        foreach (var (i, t) in changes) l[i - 1] = t;
        return string.Join('\n', l) + "\n";
    }

    [Fact]
    public async Task Empty_repo_then_commit_status_log_branches()
    {
        using var t = new TempRepo();
        Assert.Empty(await t.Git.LogAsync());
        t.Write("a.txt", "hi\n");
        var s = await t.Git.StatusAsync();
        Assert.Equal("main", s.Branch);
        Assert.Equal("a.txt", Assert.Single(s.Entries).Path);
        Assert.True(s.Entries[0].IsUntracked);

        Assert.True((await t.Git.StageAsync(["a.txt"])).Success);
        Assert.True((await t.Git.StatusAsync()).Entries[0].IsStaged);
        Assert.True((await t.Git.UnstageAsync(["a.txt"])).Success); // unborn HEAD path
        Assert.True((await t.Git.StatusAsync()).Entries[0].IsUntracked);
        await t.Git.StageAsync(["a.txt"]);
        var c = await t.Git.CommitAsync("first");
        Assert.True(c.Success, c.Message);

        t.Sh("tag", "v1");
        Assert.True((await t.Git.CreateBranchAsync("feat/x", null, true)).Success);
        t.Write("b.txt", "b\n");
        t.Commit("second");

        var log = await t.Git.LogAsync();
        Assert.Equal(["second", "first"], log.Select(l => l.Subject));
        Assert.Contains(new RefLabel("feat/x", RefKind.LocalBranch), log[0].Refs);
        Assert.Contains(new RefLabel("HEAD", RefKind.Head), log[0].Refs);
        Assert.Contains(new RefLabel("main", RefKind.LocalBranch), log[1].Refs);
        Assert.Contains(new RefLabel("v1", RefKind.Tag), log[1].Refs);
        Assert.Equal(log[1].Sha, Assert.Single(log[0].Parents));
        Assert.Equal("test@example.com", log[0].AuthorEmail);

        var branches = await t.Git.BranchesAsync();
        Assert.Equal(["feat/x", "main"], branches.Select(b => b.Name).Order());
        Assert.True(branches.Single(b => b.Name == "feat/x").IsHead);
        Assert.Equal("v1", Assert.Single(await t.Git.TagsAsync()).Name);
        Assert.Empty(await t.Git.RemotesAsync());
        Assert.Empty(await t.Git.SubmodulesAsync());

        var detail = await t.Git.ShowAsync(log[0].Sha);
        Assert.NotNull(detail);
        Assert.Equal("b.txt", Assert.Single(detail.Files).Path);
        Assert.Equal('A', detail.Files[0].Status);

        Assert.True((await t.Git.CheckoutAsync("main")).Success);
        Assert.True((await t.Git.DeleteBranchAsync("feat/x", true)).Success);
    }

    [Fact]
    public async Task Worktree_add_list_remove()
    {
        using var t = new TempRepo();
        t.Write("a.txt", "x\n");
        t.Commit("c1");
        var wt = t.Path + "-wt";
        try
        {
            var add = await t.Git.AddWorktreeAsync(wt, "side", true, null);
            Assert.True(add.Success, add.Message);
            var list = await t.Git.WorktreesAsync();
            Assert.Equal(2, list.Count);
            Assert.True(list[0].IsMain);
            Assert.Equal("side", list[1].Branch);
            Assert.Equal(Path.GetFileName(wt), Path.GetFileName(list[1].Path)); // /var vs /private/var on macOS
            Assert.True((await t.Git.RemoveWorktreeAsync(wt, false)).Success);
            Assert.Single(await t.Git.WorktreesAsync());
        }
        finally
        {
            if (Directory.Exists(wt)) Directory.Delete(wt, true);
        }
    }

    [Fact]
    public async Task Stash_push_list_apply_drop()
    {
        using var t = new TempRepo();
        t.Write("a.txt", "x\n");
        t.Commit("c1");
        t.Write("a.txt", "changed\n");
        t.Write("u.txt", "untracked\n");
        Assert.True((await t.Git.StashPushAsync("my stash", true)).Success);
        Assert.Empty((await t.Git.StatusAsync()).Entries);
        var s = Assert.Single(await t.Git.StashesAsync());
        Assert.Equal(0, s.Index);
        Assert.Contains("my stash", s.Message);
        Assert.True((await t.Git.StashApplyAsync(0, false)).Success);
        Assert.Equal(2, (await t.Git.StatusAsync()).Entries.Count);
        Assert.True((await t.Git.StashDropAsync(0)).Success);
        Assert.Empty(await t.Git.StashesAsync());
    }

    [Fact]
    public async Task Stage_and_unstage_one_hunk()
    {
        using var t = new TempRepo();
        t.Write("f.txt", Lines());
        t.Commit("base");
        t.Write("f.txt", Lines((2, "CHANGED2"), (18, "CHANGED18")));

        var diff = Assert.Single(await t.Git.DiffAsync("f.txt", false));
        Assert.Equal(2, diff.Hunks.Count);
        var r = await t.Git.StageHunkAsync(diff, diff.Hunks[0]);
        Assert.True(r.Success, r.Message);

        var cached = t.Sh("diff", "--cached");
        Assert.Contains("+CHANGED2", cached);
        Assert.DoesNotContain("CHANGED18", cached);
        var staged = Assert.Single(await t.Git.DiffAsync("f.txt", true));
        Assert.Single(staged.Hunks);
        var rest = Assert.Single(await t.Git.DiffAsync("f.txt", false));
        Assert.Single(rest.Hunks);
        Assert.Contains(rest.Hunks[0].Lines, l => l.Text == "CHANGED18");

        var u = await t.Git.UnstageHunkAsync(staged, staged.Hunks[0]);
        Assert.True(u.Success, u.Message);
        Assert.Equal("", t.Sh("diff", "--cached"));
    }

    [Fact]
    public async Task Untracked_file_diff_and_hunk_staging()
    {
        using var t = new TempRepo();
        t.Write("seed.txt", "s\n");
        t.Commit("base");
        t.Write("new.txt", "one\ntwo\n");
        var diff = Assert.Single(await t.Git.DiffAsync("new.txt", false));
        Assert.Equal(('A', "new.txt"), (diff.Status, diff.Path));
        Assert.Equal(2, diff.Hunks[0].Lines.Count);
        var r = await t.Git.StageHunkAsync(diff, diff.Hunks[0]);
        Assert.True(r.Success, r.Message);
        Assert.Contains("+two", t.Sh("diff", "--cached"));
    }

    [Fact]
    public async Task Discard_restores_tracked_and_deletes_untracked()
    {
        using var t = new TempRepo();
        t.Write("a.txt", "orig\n");
        t.Commit("base");
        t.Write("a.txt", "dirty\n");
        t.Write("junk.txt", "j\n");
        var r = await t.Git.DiscardAsync(["a.txt", "junk.txt"]);
        Assert.True(r.Success, r.Message);
        Assert.Equal("orig\n", File.ReadAllText(Path.Combine(t.Path, "a.txt")));
        Assert.False(File.Exists(Path.Combine(t.Path, "junk.txt")));
    }

    [Fact]
    public async Task Status_reports_rename_and_remote_url()
    {
        using var t = new TempRepo();
        t.Write("old.txt", "some content that is long enough to detect a rename\nsecond line\n");
        t.Commit("base");
        t.Sh("mv", "old.txt", "new.txt");
        var e = Assert.Single((await t.Git.StatusAsync()).Entries);
        Assert.Equal(("new.txt", "old.txt"), (e.Path, e.OrigPath));
        t.Sh("remote", "add", "origin", "git@github.com:o/r.git");
        Assert.Equal("https://github.com/o/r", await t.Git.RemoteWebUrlAsync());
        Assert.Equal("origin", Assert.Single(await t.Git.RemotesAsync()).Name);
    }
}
