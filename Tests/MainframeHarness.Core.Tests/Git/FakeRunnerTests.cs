using MainframeHarness.Core.Git;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Tests.Git;

internal sealed class FakeRunner : ProcessRunner
{
    public List<(string File, string Args, string? Stdin)> Calls { get; } = [];
    public Func<string, ProcessResult>? Respond { get; set; }

    public override Task<ProcessResult> RunAsync(string file, IEnumerable<string> args, string workingDirectory, string? stdin = null,
        CancellationToken cancellationToken = default)
    {
        var a = string.Join(' ', args);
        Calls.Add((file, a, stdin));
        return Task.FromResult(Respond?.Invoke(a) ?? new ProcessResult(0, "", "", file + " " + a));
    }

    public static ProcessResult Ok(string stdout = "") => new(0, stdout, "", "");
    public static ProcessResult Fail(string stderr = "boom", int code = 1) => new(code, "", stderr, "");
}

public class FakeRunnerTests
{
    [Fact]
    public async Task Push_sets_upstream_when_missing()
    {
        var r = new FakeRunner { Respond = a => a.Contains("@{u}") ? FakeRunner.Fail() : a.Contains("--abbrev-ref HEAD") ? FakeRunner.Ok("feat\n") : FakeRunner.Ok() };
        var res = await new GitClient("/x", r).PushAsync();
        Assert.True(res.Success);
        Assert.Equal("push --set-upstream origin feat", r.Calls[^1].Args);
        Assert.DoesNotContain(r.Calls, c => c.Args.Contains("--force"));
    }

    [Fact]
    public async Task Push_plain_when_upstream_exists()
    {
        var r = new FakeRunner { Respond = a => a.Contains("@{u}") ? FakeRunner.Ok("origin/main") : FakeRunner.Ok() };
        await new GitClient("/x", r).PushAsync();
        Assert.Equal("push", r.Calls[^1].Args);
    }

    [Fact]
    public async Task Unstage_on_unborn_head_removes_from_index()
    {
        var r = new FakeRunner { Respond = a => a.StartsWith("rev-parse") ? FakeRunner.Fail() : FakeRunner.Ok() };
        await new GitClient("/x", r).UnstageAsync(["a.txt"]);
        Assert.Equal("rm --cached -r -q -- a.txt", r.Calls[^1].Args);
    }

    [Fact]
    public async Task Command_lines_for_simple_writes()
    {
        var r = new FakeRunner();
        var g = new GitClient("/x", r);
        await g.CommitAsync("msg");
        await g.CommitAsync("", amend: true);
        await g.PullAsync();
        await g.FetchAsync();
        await g.CreateBranchAsync("n", "main", true);
        await g.CreateBranchAsync("n2", null, false);
        await g.DeleteBranchAsync("n", true);
        await g.AddWorktreeAsync("/wt", "b", true, "main");
        await g.AddWorktreeAsync("/wt2", "b2", false, null);
        await g.RemoveWorktreeAsync("/wt", true);
        await g.StashPushAsync("m", true);
        await g.StashApplyAsync(2, true);
        await g.StashDropAsync(1);
        Assert.Equal(
        [
            "commit -m msg", "commit --amend --no-edit", "pull --rebase --autostash", "fetch --all --prune",
            "checkout -b n main", "branch n2", "branch -D n", "worktree add -b b /wt main", "worktree add /wt2 b2",
            "worktree remove --force /wt", "stash push --include-untracked -m m", "stash pop stash@{2}", "stash drop stash@{1}",
        ], r.Calls.Select(c => c.Args));
    }

    [Fact]
    public async Task Stage_hunk_sends_patch_on_stdin()
    {
        var f = DiffParser.Parse("diff --git a/a b/a\n--- a/a\n+++ b/a\n@@ -1 +1 @@\n-x\n+y\n")[0];
        var r = new FakeRunner();
        await new GitClient("/x", r).StageHunkAsync(f, f.Hunks[0]);
        Assert.Equal("apply --cached --whitespace=nowarn -", r.Calls[0].Args);
        Assert.Equal(PatchBuilder.ForHunk(f, f.Hunks[0]), r.Calls[0].Stdin);
        await new GitClient("/x", r).UnstageHunkAsync(f, f.Hunks[0]);
        Assert.Equal("apply --cached --reverse --whitespace=nowarn -", r.Calls[1].Args);
    }

    [Fact]
    public async Task Status_failure_throws_and_log_on_failure_is_empty()
    {
        var g = new GitClient("/x", new FakeRunner { Respond = _ => FakeRunner.Fail("not a repo", 128) });
        await Assert.ThrowsAsync<InvalidOperationException>(() => g.StatusAsync());
        Assert.Empty(await g.LogAsync());
    }

    [Fact]
    public async Task Gh_checks_parse_stdout_even_when_exit_is_8_and_pr_null_on_failure()
    {
        var r = new FakeRunner { Respond = a => a.StartsWith("pr checks") ? new ProcessResult(8, """[{"name":"b","state":"PENDING","bucket":"pending","link":"u"}]""", "", "") : FakeRunner.Fail("no pr") };
        var gh = new GitHubClient("/x", r);
        Assert.Single(await gh.ChecksAsync(3));
        Assert.Null(await gh.CurrentPullRequestAsync());
        Assert.Equal("pr checks 3 --json name,state,bucket,link", r.Calls[0].Args);
    }
}
