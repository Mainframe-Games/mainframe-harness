using MainframeHarness.Core.Git;

namespace MainframeHarness.Core.Tests.Git;

public class ParserTests
{
    [Fact]
    public void Status_parses_branch_header_and_all_record_types()
    {
        var text = string.Join('\0',
            "# branch.oid abc", "# branch.head main", "# branch.upstream origin/main", "# branch.ab +2 -3",
            "1 .M N... 100644 100644 100644 a b src/a b.cs",
            "1 A. N... 000000 100644 100644 a b new.cs",
            "2 R. N... 100644 100644 100644 a b R100 renamed.cs", "old.cs",
            "u UU N... 100644 100644 100644 100644 a b c conflict.cs",
            "? untracked.txt", "! ignored.log", "");
        var s = GitParsers.ParseStatus(text);
        Assert.Equal("main", s.Branch);
        Assert.Equal("origin/main", s.Upstream);
        Assert.Equal((2, 3), (s.Ahead, s.Behind));
        Assert.False(s.IsDetached);
        Assert.Equal(6, s.Entries.Count);
        var e = s.Entries;
        Assert.Equal(new StatusEntry("src/a b.cs", null, ' ', 'M', false, false), e[0]);
        Assert.True(e[0].IsUnstaged && !e[0].IsStaged);
        Assert.True(e[1].IsStaged && !e[1].IsUnstaged);
        Assert.Equal(("renamed.cs", "old.cs", 'R'), (e[2].Path, e[2].OrigPath, e[2].Index));
        Assert.True(e[3].IsConflicted && !e[3].IsStaged && e[3].IsUnstaged);
        Assert.True(e[4].IsUntracked && e[4].IsUnstaged);
        Assert.True(e[5].IsIgnored && !e[5].IsStaged && !e[5].IsUnstaged);
    }

    [Fact]
    public void Status_without_upstream_and_detached()
    {
        var s = GitParsers.ParseStatus("# branch.oid abc\0# branch.head feature\0");
        Assert.Equal(("feature", null, 0, 0), (s.Branch, s.Upstream, s.Ahead, s.Behind));
        var d = GitParsers.ParseStatus("# branch.oid abc\0# branch.head (detached)\0");
        Assert.True(d.IsDetached);
        Assert.Null(d.Branch);
    }

    [Fact]
    public void Log_parses_commits_and_classifies_refs()
    {
        const string us = "\u001f";
        var text = "\u001e" + string.Join(us, "aaa", "aa", "bbb ccc", "Ann", "ann@x.io", "2026-01-02T03:04:05+01:00",
                       "HEAD -> refs/heads/main, tag: refs/tags/v1, refs/remotes/origin/main, refs/remotes/origin/HEAD, refs/heads/feature/x", "Fix: a | b")
                   + "\n\u001e" + string.Join(us, "ddd", "dd", "", "Bob", "b@x.io", "2026-01-01T00:00:00Z", "", "Root");
        var log = GitParsers.ParseLog(text);
        Assert.Equal(2, log.Count);
        Assert.Equal(["bbb", "ccc"], log[0].Parents);
        Assert.Equal("Fix: a | b", log[0].Subject);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(1)), log[0].AuthorDate);
        Assert.Equal(
            [new RefLabel("HEAD", RefKind.Head), new RefLabel("main", RefKind.LocalBranch), new RefLabel("v1", RefKind.Tag),
             new RefLabel("origin/main", RefKind.RemoteBranch), new RefLabel("feature/x", RefKind.LocalBranch)],
            log[0].Refs);
        Assert.Empty(log[1].Parents);
        Assert.Empty(log[1].Refs);
    }

    [Fact]
    public void Refs_detached_head()
    {
        Assert.Equal([new RefLabel("HEAD", RefKind.Head)], GitParsers.ParseRefs("HEAD"));
    }

    [Fact]
    public void Branches_skip_remote_head_and_read_tracking()
    {
        const string us = "\u001f";
        var text = string.Join('\n',
            string.Join(us, "refs/heads/main", "*", "a1", "origin/main", "[ahead 2, behind 1]"),
            string.Join(us, "refs/heads/feat", " ", "b2", "", ""),
            string.Join(us, "refs/heads/gone", " ", "c3", "origin/gone", "[gone]"),
            string.Join(us, "refs/remotes/origin/HEAD", " ", "a1", "", ""),
            string.Join(us, "refs/remotes/origin/main", " ", "a1", "", ""), "");
        var b = GitParsers.ParseBranches(text);
        Assert.Equal(4, b.Count);
        Assert.Equal(new Branch("main", false, true, "a1", "origin/main", 2, 1), b[0]);
        Assert.Equal(new Branch("feat", false, false, "b2", null, 0, 0), b[1]);
        Assert.Equal((0, 0), (b[2].Ahead, b[2].Behind));
        Assert.Equal(new Branch("origin/main", true, false, "a1", null, 0, 0), b[3]);
        Assert.Equal((3, 0), GitParsers.ParseTrack("[ahead 3]"));
    }

    [Fact]
    public void Tags_prefer_peeled_sha()
    {
        var t = GitParsers.ParseTags("v2\u001fobj2\u001f\nv1\u001ftagobj\u001fcommit1\n");
        Assert.Equal([new Tag("v2", "obj2"), new Tag("v1", "commit1")], t);
    }

    [Fact]
    public void Remotes_use_fetch_urls()
    {
        var r = GitParsers.ParseRemotes("origin\tgit@github.com:o/r.git (fetch)\norigin\tgit@github.com:o/r.git (push)\n");
        Assert.Equal([new Remote("origin", "git@github.com:o/r.git")], r);
    }

    [Fact]
    public void Worktrees_main_linked_detached_bare()
    {
        var text = "worktree /repo\nHEAD aaa\nbranch refs/heads/main\n\n" +
                   "worktree /repo-wt/feat\nHEAD bbb\nbranch refs/heads/feat/x\nlocked reason here\n\n" +
                   "worktree /repo-wt/det\nHEAD ccc\ndetached\nprunable gitdir file points to non-existent location\n\n";
        var w = GitParsers.ParseWorktrees(text);
        Assert.Equal(3, w.Count);
        Assert.Equal(new Worktree("/repo", "aaa", "main", true, false, false, false, false), w[0]);
        Assert.Equal(new Worktree("/repo-wt/feat", "bbb", "feat/x", false, false, false, true, false), w[1]);
        Assert.True(w[2].IsDetached && w[2].IsPrunable && w[2].Branch is null);
        var bare = GitParsers.ParseWorktrees("worktree /bare.git\nbare\n\n");
        Assert.True(bare[0].IsBare && bare[0].IsMain);
    }

    [Fact]
    public void Stashes_parse_index_and_message()
    {
        var s = GitParsers.ParseStashes("stash@{0}\u001fWIP on main: abc msg\nstash@{1}\u001fOn main: named\n");
        Assert.Equal([new Stash(0, "stash@{0}", "WIP on main: abc msg"), new Stash(1, "stash@{1}", "On main: named")], s);
    }

    [Fact]
    public void Submodules_parse_states()
    {
        var text = " 1111111111111111111111111111111111111111 libs/a (v1.0)\n-2222222222222222222222222222222222222222 libs/b c\n+3333 libs/c (heads/main)\n";
        var s = GitParsers.ParseSubmodules(text);
        Assert.Equal(3, s.Count);
        Assert.Equal(("libs/a", ' '), (s[0].Path, s[0].State));
        Assert.Equal(("libs/b c", '-'), (s[1].Path, s[1].State));
        Assert.Equal('+', s[2].State);
        Assert.Empty(GitParsers.ParseSubmodules(""));
    }

    [Theory]
    [InlineData("git@github.com:o/r.git", "https://github.com/o/r")]
    [InlineData("ssh://git@github.com/o/r", "https://github.com/o/r")]
    [InlineData("ssh://git@github.com:22/o/r.git", "https://github.com/o/r")]
    [InlineData("https://github.com/o/r.git", "https://github.com/o/r")]
    [InlineData("https://user:tok@github.com/o/r/", "https://github.com/o/r")]
    [InlineData("git@gitlab.com:g/sub/r.git", "https://gitlab.com/g/sub/r")]
    [InlineData("git://example.org/x.git", "https://example.org/x")]
    public void GitHub_urls_convert(string remote, string expected) => Assert.Equal(expected, GitHubUrls.ToWebUrl(remote));

    [Theory]
    [InlineData("/local/path/repo")]
    [InlineData("")]
    [InlineData("file:///x/y")]
    public void GitHub_urls_unknown_is_null(string remote) => Assert.Null(GitHubUrls.ToWebUrl(remote));

    [Fact]
    public void GitHub_commit_and_branch_urls()
    {
        Assert.Equal("https://github.com/o/r/commit/abc", GitHubUrls.CommitUrl("https://github.com/o/r/", "abc"));
        Assert.Equal("https://github.com/o/r/tree/feat/a%20b", GitHubUrls.BranchUrl("https://github.com/o/r", "feat/a b"));
    }

    [Fact]
    public void GitHub_json_pull_request_and_checks()
    {
        var pr = GitHubClient.ParsePullRequest("""{"number":7,"title":"T","url":"https://x/7","state":"OPEN","isDraft":true,"headRefName":"feat"}""");
        Assert.Equal(new PullRequest(7, "T", "https://x/7", "OPEN", true, "feat"), pr);
        Assert.Null(GitHubClient.ParsePullRequest("not json"));

        var checks = GitHubClient.ParseChecks("""
            [{"name":"build","state":"SUCCESS","bucket":"pass","link":"https://l/1"},
             {"name":"lint","state":"IN_PROGRESS","bucket":"pending","link":""},
             {"name":"test","state":"FAILURE","bucket":"fail"},
             {"name":"docs","state":"SKIPPED","bucket":"skipping","link":null}]
            """);
        Assert.Equal(4, checks.Count);
        Assert.Equal("https://l/1", checks[0].Link);
        Assert.Null(checks[1].Link);
        var s = CheckSummary.From(checks);
        Assert.Equal((1, 1, 1, "fail"), (s.Passed, s.Failed, s.Pending, s.Overall));
        Assert.Equal("pending", CheckSummary.From(checks.Where(c => c.Bucket != "fail")).Overall);
        Assert.Equal("none", CheckSummary.From([]).Overall);
        Assert.Empty(GitHubClient.ParseChecks(""));
    }
}
