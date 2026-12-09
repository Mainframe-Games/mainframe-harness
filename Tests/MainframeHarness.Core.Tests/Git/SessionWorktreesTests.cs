using MainframeHarness.Core.Git;

namespace MainframeHarness.Core.Tests.Git;

public class SessionWorktreesTests
{
    private static TempRepo RepoWithCommit()
    {
        var repo = new TempRepo();
        repo.Write("a.txt", "a");
        repo.Commit("first");
        return repo;
    }

    [Fact]
    public void NewNameSkipsTakenNames()
    {
        var seen = new HashSet<string>();
        var random = new Random(1);
        for (var i = 0; i < 50; i++)
            Assert.True(seen.Add(SessionWorktrees.NewName(random, seen.Contains)));
        // Every plain word pair taken: the name gets a number.
        Assert.Matches("^[a-z]+-[a-z]+-\\d+$", SessionWorktrees.NewName(random, n => !char.IsDigit(n[^1])));
    }

    [Fact]
    public void IsSessionWorktreeOnlyDirectlyUnderTheRoot()
    {
        Assert.True(SessionWorktrees.IsSessionWorktree("/r", "/r/.claude/worktrees/swift-turing"));
        Assert.True(SessionWorktrees.IsSessionWorktree("/r", "/r/.claude/worktrees/swift-turing/"));
        Assert.False(SessionWorktrees.IsSessionWorktree("/r", "/r"));
        Assert.False(SessionWorktrees.IsSessionWorktree("/r", "/r/.claude/worktrees/a/b"));
        Assert.False(SessionWorktrees.IsSessionWorktree("/r", "/other/.claude/worktrees/a"));
    }

    [Fact]
    public async Task CreateMakesBranchFolderAndExcludeLineOnce()
    {
        using var repo = RepoWithCommit();
        var (path, error) = await SessionWorktrees.CreateAsync(repo.Path, new Random(2));
        Assert.Null(error);
        Assert.True(Directory.Exists(path));
        Assert.True(SessionWorktrees.IsSessionWorktree(repo.Path, path!));
        Assert.Equal(SessionWorktrees.BranchFor(Path.GetFileName(path!)), repo.Sh("-C", path!, "branch", "--show-current").Trim());
        Assert.Empty(repo.Sh("status", "--porcelain").Trim());

        var (second, _) = await SessionWorktrees.CreateAsync(repo.Path, new Random(2));
        Assert.NotEqual(path, second);
        var exclude = File.ReadAllLines(Path.Combine(repo.Path, ".git", "info", "exclude"));
        Assert.Single(exclude, l => l == SessionWorktrees.ExcludeLine);
    }

    [Fact]
    public async Task CreateFailsOutsideARepository()
    {
        var dir = Directory.CreateTempSubdirectory("mfh-nogit-").FullName;
        try
        {
            var (path, error) = await SessionWorktrees.CreateAsync(dir, new Random(3));
            Assert.Null(path);
            Assert.NotNull(error);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task RemoveIfEmptyRemovesAnUntouchedWorktreeAndItsBranch()
    {
        using var repo = RepoWithCommit();
        var (path, _) = await SessionWorktrees.CreateAsync(repo.Path, new Random(4));
        Assert.Null(await SessionWorktrees.RemoveIfEmptyAsync(repo.Path, path!));
        Assert.False(Directory.Exists(path));
        Assert.DoesNotContain(SessionWorktrees.BranchFor(Path.GetFileName(path!)), repo.Sh("branch", "--list"));
    }

    [Fact]
    public async Task RemoveIfEmptyKeepsChangedFiles()
    {
        using var repo = RepoWithCommit();
        var (path, _) = await SessionWorktrees.CreateAsync(repo.Path, new Random(5));
        File.WriteAllText(Path.Combine(path!, "new.txt"), "x");
        Assert.Equal("1 changed file", await SessionWorktrees.RemoveIfEmptyAsync(repo.Path, path!));
        Assert.True(Directory.Exists(path));
    }

    [Fact]
    public async Task RemoveIfEmptyKeepsCommitsNoOtherBranchHasThenRemovesOnceMerged()
    {
        using var repo = RepoWithCommit();
        var (path, _) = await SessionWorktrees.CreateAsync(repo.Path, new Random(6));
        File.WriteAllText(Path.Combine(path!, "b.txt"), "b");
        repo.Sh("-C", path!, "add", "-A");
        repo.Sh("-C", path!, "commit", "-q", "-m", "work");
        Assert.Equal("1 commit on no other branch", await SessionWorktrees.RemoveIfEmptyAsync(repo.Path, path!));
        Assert.True(Directory.Exists(path));

        repo.Sh("merge", "-q", "--ff-only", SessionWorktrees.BranchFor(Path.GetFileName(path!)));
        Assert.Null(await SessionWorktrees.RemoveIfEmptyAsync(repo.Path, path!));
        Assert.False(Directory.Exists(path));
    }
}
