using MainframeHarness.Core.Projects;

namespace MainframeHarness.Core.Tests.Projects;

public sealed class ProjectScannerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("harness-scan").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private string Make(string name, bool gitFile = false, string? file = null)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        if (gitFile) File.WriteAllText(Path.Combine(dir, ".git"), "gitdir: /x/repo/.git/worktrees/w\n");
        else Directory.CreateDirectory(Path.Combine(dir, ".git"));
        if (file is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, file))!);
            File.WriteAllText(Path.Combine(dir, file), "");
        }

        return dir;
    }

    [Fact]
    public void FindsReposSortedAndFlagsWorkflowAndJustfile()
    {
        Make("zeta");
        Make("alpha", file: ".agents/workflow.md");
        var wt = Make("beta", gitFile: true, file: "justfile");
        Directory.CreateDirectory(Path.Combine(_root, "plain"));
        var found = ProjectScanner.Scan([_root, _root], new HashSet<string>());
        Assert.Equal(["alpha", "beta", "zeta"], found.Select(p => p.Name));
        Assert.True(found[0].HasWorkflow);
        Assert.False(found[0].HasJustfile);
        Assert.True(found[1].HasJustfile);
        Assert.Equal("/x/repo", ProjectScanner.WorktreeOwner(wt));
        Assert.Null(ProjectScanner.WorktreeOwner(found[0].Path));
    }

    [Fact]
    public void HiddenAreLeftOutAndRootRepoCounts()
    {
        var a = Make("a");
        Make("b");
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        var found = ProjectScanner.Scan([_root, "/nonexistent-harness-root"], new HashSet<string> { a });
        Assert.Equal(new[] { "b", Path.GetFileName(_root) }.Order(), found.Select(p => p.Name).Order());
    }

    [Fact]
    public void OpenedFoldersAreListedGitOrNotWithoutDuplicates()
    {
        var repo = Make("repo");
        var plain = Path.Combine(_root, "plain", "folder");
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "justfile"), "");
        var missing = Path.Combine(_root, "gone");
        var hidden = Path.Combine(_root, "hidden");
        Directory.CreateDirectory(hidden);

        var list = ProjectScanner.Scan([_root], [plain + "/", repo, missing, hidden], new HashSet<string> { hidden });

        Assert.Equal(["folder", "repo"], list.Select(p => p.Name));
        Assert.True(list[0].HasJustfile);
        Assert.False(ProjectScanner.IsRepo(plain));
        Assert.True(ProjectScanner.IsRepo(repo));
    }
}
