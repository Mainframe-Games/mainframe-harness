using System.Globalization;
using System.Text;
using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Git;

namespace MainframeHarness.Ui;

/// <summary>
/// The full-window Git view: refs (branches, worktrees with their Claude sessions, remotes, tags, stashes,
/// submodules), the commit graph and the selected commit's detail and diff.
/// </summary>
internal sealed partial class HarnessUi
{
    private const int GraphMaxRows = 300;

    /// <summary>_gvSelected when the working tree, not a commit, is selected: the detail pane stages and commits.</summary>
    private const int WorkingTree = -1;

    private const int LanePitch = 14;

    private IReadOnlyList<Commit>? _gvLog;
    private IReadOnlyList<GraphRow> _gvRows = [];
    private int _gvSelected;
    private int _gvFile;
    private CommitDetail? _gvDetail;
    private GitRefs? _gvRefs;

    private sealed record GitRefs(
        IReadOnlyList<Branch> Branches,
        IReadOnlyList<Tag> Tags,
        IReadOnlyList<Remote> Remotes,
        IReadOnlyList<Worktree> Worktrees,
        IReadOnlyList<Stash> Stashes,
        IReadOnlyList<Submodule> Submodules);

    private void RegisterGitViewActions(Action<string, Action<string?>> on)
    {
        on("git-fetch", _ => GitWrite(g => g.FetchAsync(), "Fetched", refreshPr: true));
        on("git-pull", _ => GitWrite(g => g.PullAsync(), "Pulled"));
        on("git-stash", _ => GitWrite(g => g.StashPushAsync(null, includeUntracked: true), "Changes stashed"));
        on("git-refresh", _ => RefreshGitView());
        on("git-init", _ =>
        {
            if (_current is not { } p) return;
            _ui.Run(() => Core.Process.ProcessRunner.Default.RunAsync("git", ["init"], p.Info.Path), r =>
            {
                ReportResult(r, "Initialized a Git repository");
                RefreshStatus(p);
                RenderProjects();
            });
        });
        on("git-new-branch", _ => NewBranchDialog(null));
        on("git-new-worktree", _ => NewWorktreeDialog());
        on("gv-select", arg =>
        {
            if (int.TryParse(arg, CultureInfo.InvariantCulture, out var i)) SelectCommit(i);
        });
        on("gv-file", arg =>
        {
            if (int.TryParse(arg, CultureInfo.InvariantCulture, out var i)) { _gvFile = i; RenderCommitDetail(); }
        });
        on("gv-github", _ => { if (SelectedCommit is { } c) OpenGitHub(c.Sha); });
        on("gv-branch-here", _ => { if (SelectedCommit is { } c) NewBranchDialog(c.Sha); });
        on("gv-ask", _ =>
        {
            if (SelectedCommit is not { } c) return;
            _gitViewOpen = false;
            ApplyViewState();
            var input = GetElementById("composer-input");
            if (input is not null)
            {
                input.Value = $"About commit {c.ShortSha} (\"{c.Subject}\"): ";
                input.Focus();
            }
        });
        on("branch-checkout", arg =>
        {
            if (arg is null) return;
            Confirm("Check out branch", $"Switch this working tree to {arg}?", "Check out",
                () => GitWrite(g => g.CheckoutAsync(arg), $"On {arg}"));
        });
        on("branch-delete", arg =>
        {
            if (arg is null) return;
            Confirm("Delete branch", $"Delete the local branch {arg}? Git refuses if it is not merged.", "Delete",
                () => GitWrite(g => g.DeleteBranchAsync(arg, force: false), $"Deleted {arg}"));
        });
        on("wt-vscode", arg => { if (arg is not null) _ui.Run(() => _launcher.OpenInVsCodeAsync(arg), r => ReportResult(r, "Opened in VS Code")); });
        on("wt-terminal", arg => { if (arg is not null) _ui.Run(() => _launcher.OpenTerminalAsync(arg), r => ReportResult(r, null)); });
        on("wt-claude", arg => { if (arg is not null) OpenSessionIn(arg); });
        on("wt-remove", arg =>
        {
            if (arg is null) return;
            Confirm("Remove worktree", $"Remove the worktree at {arg}? Git refuses if it has uncommitted changes; its branch stays.",
                "Remove", () => GitWrite(g => g.RemoveWorktreeAsync(arg, force: false), "Worktree removed"));
        });
        on("stash-apply", arg => { if (int.TryParse(arg, CultureInfo.InvariantCulture, out var i)) GitWrite(g => g.StashApplyAsync(i, pop: false), "Stash applied"); });
        on("stash-pop", arg => { if (int.TryParse(arg, CultureInfo.InvariantCulture, out var i)) GitWrite(g => g.StashApplyAsync(i, pop: true), "Stash popped"); });
        on("stash-drop", arg =>
        {
            if (!int.TryParse(arg, CultureInfo.InvariantCulture, out var i)) return;
            Confirm("Drop stash", $"Drop stash@{{{i}}}? Its changes are lost.", "Drop", () => GitWrite(g => g.StashDropAsync(i), "Stash dropped"));
        });
    }

    private Commit? SelectedCommit => _gvLog is { } log && _gvSelected >= 0 && _gvSelected < log.Count ? log[_gvSelected] : null;

    private void NewBranchDialog(string? startPoint) =>
        ShowDialog("New branch", startPoint is null ? "Create a branch at HEAD and check it out." : $"Create a branch at {startPoint[..Math.Min(7, startPoint.Length)]} and check it out.",
            "", "Create", name =>
            {
                name = name.Trim();
                if (name.Length > 0) GitWrite(g => g.CreateBranchAsync(name, startPoint, checkout: true), $"On {name}");
            });

    private void NewWorktreeDialog()
    {
        if (_current is not { } p) return;
        var parent = Path.Combine(Path.GetDirectoryName(p.Info.Path) ?? p.Info.Path, Path.GetFileName(p.Info.Path) + "-wt");
        ShowDialog("New worktree", $"New branch and worktree under {parent.Replace(Home, "~", StringComparison.Ordinal)}/<name>.", "", "Create", name =>
        {
            name = name.Trim();
            if (name.Length == 0) return;
            var path = Path.Combine(parent, name.Replace('/', '-'));
            GitWrite(g => g.AddWorktreeAsync(path, name, createBranch: true, startPoint: null), $"Worktree at {path}");
        });
    }

    private void RefreshGitView()
    {
        if (_current is { IsGit: false })
        {
            SetRml("refs", "");
            SetRml("cd-left", "");
            SetRml("cd-right", "");
            SetRml("graph", $"<div class=\"empty-title\">This folder is not a Git repository.</div>"
                + $"<div class=\"row\" style=\"justify-content: center;\"><div class=\"btn\" {Markup.Act("git-init")}>{Markup.Icon("branch")}Initialize Git</div></div>");
            return;
        }

        if (_current is not { IsGit: true } p) return;
        _ui.Run(async () =>
        {
            var g = p.Git;
            var log = g.LogAsync(GraphMaxRows, allRefs: true);
            var branches = g.BranchesAsync();
            var tags = g.TagsAsync();
            var remotes = g.RemotesAsync();
            var worktrees = g.WorktreesAsync();
            var stashes = g.StashesAsync();
            var submodules = g.SubmodulesAsync();
            await Task.WhenAll(log, branches, tags, remotes, worktrees, stashes, submodules).ConfigureAwait(false);
            var rows = GraphLayout.Compute(log.Result);
            return (log.Result, rows, new GitRefs(branches.Result, tags.Result, remotes.Result, worktrees.Result, stashes.Result, submodules.Result));
        }, r =>
        {
            if (p != _current) return;
            var selectedSha = SelectedCommit?.Sha;
            _gvLog = r.Item1;
            _gvRows = r.rows;
            _gvRefs = r.Item3;
            var keep = selectedSha is null ? -1 : _gvLog.ToList().FindIndex(c => c.Sha == selectedSha);
            RenderRefs();
            RenderGraph();
            // Nothing picked yet: open on the working tree when there is something to commit, else on HEAD.
            var fallback = p.ChangeCount > 0 ? WorkingTree : 0;
            SelectCommit(_gvSelected == WorkingTree ? WorkingTree : keep >= 0 ? keep : fallback);
        });
    }

    private void SelectCommit(int index)
    {
        if (_current is not { } p) return;
        if (index == WorkingTree)
        {
            _gvSelected = WorkingTree;
            _gvDetail = null;
            RenderGraph();
            RenderCommitDetail();
            ApplyViewState();
            return;
        }

        if (_gvLog is null || index < 0 || index >= _gvLog.Count) return;
        _gvSelected = index;
        _gvFile = 0;
        RenderGraph();
        ApplyViewState();
        var sha = _gvLog[index].Sha;
        _ui.Run(() => p.Git.ShowAsync(sha), detail =>
        {
            if (SelectedCommit?.Sha != sha) return;
            _gvDetail = detail;
            RenderCommitDetail();
        });
    }

    // ── Rendering ────────────────────────────────────────────────────────────

    private void RenderRefs()
    {
        if (_gvRefs is not { } refs || _current is not { } p) return;
        var sb = new StringBuilder();

        sb.Append("<div class=\"label\">BRANCHES</div>");
        foreach (var b in refs.Branches.Where(b => !b.IsRemote))
        {
            var track = b.Ahead > 0 || b.Behind > 0 ? $"<span class=\"dim small\">{Markup.AheadBehind(b.Ahead, b.Behind)}</span>" : "";
            sb.Append($"<div class=\"ref row{(b.IsHead ? " head" : "")}\" title=\"Check out {Markup.E(b.Name)}\" {(b.IsHead ? "" : Markup.Act("branch-checkout", b.Name))}>")
              .Append(Markup.Icon("branch", "ic-sm" + (b.IsHead ? " c-amber" : "")))
              .Append($"<div class=\"spacer ellipsis\" style=\"margin-left: 6dp;\">{Markup.E(b.Name)}</div>{track}");
            if (!b.IsHead)
                sb.Append($"<div class=\"btn icon-only\" title=\"Delete {Markup.E(b.Name)}\" {Markup.Act("branch-delete", b.Name)}>{Markup.Icon("trash", "ic-sm")}</div>");
            sb.Append("</div>");
        }

        sb.Append($"<div class=\"row label\"><div class=\"spacer\">WORKTREES</div><div class=\"btn icon-only\" title=\"New worktree\" {Markup.Act("git-new-worktree")}>{Markup.Icon("plus", "ic-sm")}</div></div>");
        foreach (var w in refs.Worktrees.Where(w => !w.IsBare))
        {
            var session = p.Sessions.FirstOrDefault(s => PathEquals(s.Options.WorkingDirectory, w.Path));
            var badge = session?.State switch
            {
                SessionState.Working => "<span class=\"badge working\">Claude working</span>",
                SessionState.NeedsYou => "<span class=\"badge needs\">needs you</span>",
                not null => "<span class=\"badge head\">session</span>",
                _ => w.IsMain ? "<span class=\"badge head\">main</span>" : "",
            };
            sb.Append("<div class=\"wt\">")
              .Append($"<div class=\"row\">{Markup.Icon("worktree", "ic-sm")}<div class=\"spacer ellipsis\" style=\"margin-left: 6dp;\">{Markup.E(w.Branch ?? (w.IsDetached ? "detached" : "?"))}</div>{badge}</div>")
              .Append($"<div class=\"mono small dim ellipsis\" style=\"margin: 3dp 0dp 6dp 0dp;\">{Markup.E(w.Path.Replace(Home, "~", StringComparison.Ordinal))}</div>")
              .Append("<div class=\"row\">")
              .Append($"<div class=\"mini\" title=\"Open in VS Code\" {Markup.Act("wt-vscode", w.Path)}>VS Code</div>")
              .Append($"<div class=\"mini\" title=\"Claude Code session here\" {Markup.Act("wt-claude", w.Path)}>Claude</div>")
              .Append($"<div class=\"mini\" title=\"Terminal here\" {Markup.Act("wt-terminal", w.Path)}>Terminal</div>");
            if (!w.IsMain)
                sb.Append($"<div class=\"mini\" title=\"Remove this worktree\" {Markup.Act("wt-remove", w.Path)}>Remove</div>");
            sb.Append("</div></div>");
        }

        if (refs.Remotes.Count > 0)
        {
            sb.Append("<div class=\"label\">REMOTES</div>");
            foreach (var r in refs.Remotes.DistinctBy(r => r.Name))
            {
                sb.Append($"<div class=\"ref row\">{Markup.Icon("github", "ic-sm")}<div class=\"spacer ellipsis\" style=\"margin-left: 6dp;\">{Markup.E(r.Name)}</div></div>");
                foreach (var b in refs.Branches.Where(b => b.IsRemote && b.Name.StartsWith(r.Name + "/", StringComparison.Ordinal)).Take(25))
                    sb.Append($"<div class=\"ref dim ellipsis\" style=\"padding-left: 26dp;\">{Markup.E(b.Name[(r.Name.Length + 1)..])}</div>");
            }
        }

        AppendRefList(sb, "TAGS", refs.Tags.Take(30).Select(t => t.Name), "check");

        if (refs.Stashes.Count > 0)
        {
            sb.Append("<div class=\"label\">STASHES</div>");
            foreach (var s in refs.Stashes)
            {
                var i = s.Index.ToString(CultureInfo.InvariantCulture);
                sb.Append($"<div class=\"wt\"><div class=\"ellipsis\">{Markup.E(s.Message)}</div><div class=\"row\" style=\"margin-top: 5dp;\">")
                  .Append($"<div class=\"mini\" title=\"Apply and keep\" {Markup.Act("stash-apply", i)}>Apply</div>")
                  .Append($"<div class=\"mini\" title=\"Apply and drop\" {Markup.Act("stash-pop", i)}>Pop</div>")
                  .Append($"<div class=\"mini\" title=\"Drop\" {Markup.Act("stash-drop", i)}>Drop</div></div></div>");
            }
        }

        AppendRefList(sb, "SUBMODULES", refs.Submodules.Select(s => $"{s.Path} {s.Sha[..Math.Min(7, s.Sha.Length)]}"), "folder");
        SetRml("refs", sb.ToString());
    }

    private static void AppendRefList(StringBuilder sb, string title, IEnumerable<string> names, string icon)
    {
        var first = true;
        foreach (var name in names)
        {
            if (first) { sb.Append($"<div class=\"label\">{title}</div>"); first = false; }
            sb.Append($"<div class=\"ref row\">{Markup.Icon(icon, "ic-sm")}<div class=\"spacer ellipsis\" style=\"margin-left: 6dp;\">{Markup.E(name)}</div></div>");
        }
    }

    private void RenderGraph()
    {
        if (_gvLog is not { } log) return;
        var lanes = Math.Min(12, _gvRows.Count == 0 ? 1 : _gvRows.Max(r => r.LaneCount));
        var width = Math.Max(100, 16 + lanes * LanePitch);
        var sb = new StringBuilder();
        var changes = _current?.ChangeCount ?? 0;
        if (changes > 0)
        {
            var wtCls = _gvSelected == WorkingTree ? " sel" : "";
            sb.Append($"<div class=\"grow row{wtCls}\" {Markup.Act("gv-select", "-1")} title=\"Uncommitted changes: stage and commit\">")
              .Append($"<div class=\"gcell\" style=\"width: {width}dp;\"><div class=\"gnode wip\" style=\"left: 7dp;\"></div></div>")
              .Append($"<div class=\"gdesc dim\">Uncommitted changes ({changes})</div><div class=\"gauthor\"></div><div class=\"gdate\">now</div><div class=\"gsha\"></div></div>");
        }

        for (var i = 0; i < log.Count && i < _gvRows.Count; i++)
        {
            var c = log[i];
            var row = _gvRows[i];
            var cls = (i % 2 == 1 ? " odd" : "") + (i == _gvSelected ? " sel" : "");
            sb.Append($"<div class=\"grow row{cls}\" {Markup.Act("gv-select", i.ToString(CultureInfo.InvariantCulture))}>")
              .Append($"<div class=\"gcell\" style=\"width: {width}dp;\">");
            foreach (var seg in row.Segments)
            {
                if (seg.Lane >= lanes) continue;
                var (top, height) = seg.Part switch { SegmentPart.Upper => (0, 14), SegmentPart.Lower => (14, 14), _ => (0, 28) };
                sb.Append($"<div class=\"gseg\" style=\"left: {LaneX(seg.Lane) + 4}dp; top: {top}dp; height: {height}dp; background-color: {Color(seg.Color)};\"></div>");
            }

            foreach (var link in row.Links)
            {
                var a = Math.Min(Math.Min(link.FromLane, link.ToLane), lanes - 1);
                var b = Math.Min(Math.Max(link.FromLane, link.ToLane), lanes - 1);
                if (a == b) continue;
                sb.Append($"<div class=\"glink\" style=\"left: {LaneX(a) + 5}dp; width: {(b - a) * LanePitch}dp; background-color: {Color(link.Color)};\"></div>");
            }

            if (row.Lane < lanes)
                sb.Append($"<div class=\"gnode\" style=\"left: {LaneX(row.Lane)}dp; background-color: {Color(row.Color)};\"></div>");
            sb.Append("</div><div class=\"gdesc ellipsis\">");
            foreach (var r in c.Refs)
                sb.Append($"<span class=\"rl {RefClass(r.Kind)}\">{Markup.E(r.Name)}</span>");
            sb.Append(Markup.E(c.Subject))
              .Append($"</div><div class=\"gauthor\">{Markup.E(c.AuthorName)}</div><div class=\"gdate\">{Markup.Ago(c.AuthorDate)}</div><div class=\"gsha\">{c.ShortSha}</div></div>");
        }

        if (log.Count == 0)
            sb.Append("<div class=\"empty\">No commits yet.</div>");
        SetRml("graph", sb.ToString());
    }

    private static int LaneX(int lane) => 8 + lane * LanePitch;

    private static string Color(int index) => Markup.LaneColors[((index % Markup.LaneColors.Length) + Markup.LaneColors.Length) % Markup.LaneColors.Length];

    private static string RefClass(RefKind kind) => kind switch
    {
        RefKind.Head => "head",
        RefKind.LocalBranch => "local",
        RefKind.RemoteBranch => "remote",
        _ => "tag",
    };

    private void RenderCommitDetail()
    {
        if (_gvSelected == WorkingTree)
        {
            RenderWorkingTree();
            return;
        }

        if (_gvDetail is not { } d)
        {
            SetRml("cd-left", "");
            SetRml("cd-right", "");
            return;
        }

        var c = d.Commit;
        var left = new StringBuilder();
        left.Append($"<div style=\"font-weight: bold; font-size: 14dp; margin-bottom: 6dp;\">{Markup.E(c.Subject)}</div>");
        if (d.Body.Trim().Length > 0)
            left.Append($"<div class=\"small\" style=\"white-space: pre-wrap; color: #c9cedb; margin-bottom: 8dp;\">{Markup.E(Markup.Trim(d.Body.Trim(), 1500))}</div>");
        left.Append($"<div class=\"kv row\"><div class=\"k\">SHA</div><div>{c.Sha}</div></div>")
            .Append($"<div class=\"kv row\"><div class=\"k\">Author</div><div>{Markup.E(c.AuthorName)} &lt;{Markup.E(c.AuthorEmail)}&gt;</div></div>")
            .Append($"<div class=\"kv row\"><div class=\"k\">Date</div><div>{c.AuthorDate.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)}</div></div>")
            .Append($"<div class=\"kv row\"><div class=\"k\">Parents</div><div>{string.Join(" ", c.Parents.Select(x => x[..Math.Min(7, x.Length)]))}</div></div>")
            .Append("<div class=\"row btnrow\" style=\"margin: 10dp 0dp;\">")
            .Append($"<div class=\"btn\" title=\"Ask Claude Code about this commit\" {Markup.Act("gv-ask")}>{Markup.Icon("claude")}Ask Claude</div>")
            .Append($"<div class=\"btn\" title=\"Open this commit on GitHub\" {Markup.Act("gv-github")}>{Markup.Icon("github")}GitHub</div>")
            .Append($"<div class=\"btn icon-only\" title=\"New branch at this commit\" {Markup.Act("gv-branch-here")}>{Markup.Icon("branch")}</div>")
            .Append("</div>")
            .Append($"<div class=\"label\">FILES ({d.Files.Count})</div>");
        for (var i = 0; i < d.Files.Count; i++)
        {
            var f = d.Files[i];
            var sel = i == _gvFile ? " sel" : "";
            left.Append($"<div class=\"change row{sel}\" {Markup.Act("gv-file", i.ToString(CultureInfo.InvariantCulture))}><div class=\"st\">{f.Status}</div><div class=\"path ellipsis\">{Markup.E(f.Path)}</div></div>");
        }

        SetRml("cd-left", left.ToString());
        var right = new StringBuilder();
        if (_gvFile >= 0 && _gvFile < d.Files.Count)
        {
            var file = d.Files[_gvFile];
            if (_current is { } p && IsImage(file.Path))
                AppendImageDiff(right,
                    file.Status == 'A' ? default : Picture(p, $"{c.Sha}^:{file.OldPath ?? file.Path}", null),
                    file.Status == 'D' ? default : Picture(p, $"{c.Sha}:{file.Path}", null), file.Status);
            // An SVG is text as well as a picture: keep the diff that can be read.
            if (_current is null || !IsImage(file.Path) || !file.IsBinary && file.Hunks.Count > 0 && !IsLfsPointer(file))
                AppendDiff(right, file, staged: false, maxLines: 600, hunkButtons: false);
        }

        SetRml("cd-right", right.ToString());
    }

    /// <summary>
    /// Staging a file moves it to the other list and empties the diff the pane was showing: follow it across, and let
    /// it go when it is gone (committed, discarded) rather than leaving the pane on "Loading diff…".
    /// </summary>
    private void FollowSelection(List<StatusEntry> staged, List<StatusEntry> unstaged)
    {
        if (_selectedChange is not { } sel)
            return;
        var here = sel.Staged ? staged : unstaged;
        if (here.Any(e => e.Path == sel.Path))
            return;
        var other = sel.Staged ? unstaged : staged;
        if (other.Any(e => e.Path == sel.Path))
        {
            _selectedChange = (sel.Path, !sel.Staged);
            _selectedDiff = null;
            LoadSelectedDiff();
        }
        else
        {
            _selectedChange = null;
            _selectedDiff = null;
        }
    }

    /// <summary>The detail pane for the working tree: staged and unstaged files on the left, the selected diff on the right.</summary>
    private void RenderWorkingTree()
    {
        if (_current?.Status is not { } s)
        {
            SetRml("cd-left", "<div class=\"dim\">Reading git status…</div>");
            SetRml("cd-right", "");
            return;
        }

        var staged = s.Entries.Where(e => e.IsStaged).ToList();
        var unstaged = s.Entries.Where(e => e.IsUnstaged || e.IsUntracked).ToList();
        FollowSelection(staged, unstaged);
        var left = new StringBuilder();
        if (staged.Count > 0)
        {
            left.Append($"<div class=\"row label\"><div class=\"spacer\">STAGED · {staged.Count}</div>")
                .Append($"<div class=\"btn\" style=\"height: 20dp; font-size: 10dp;\" {Markup.Act("unstage-all")}>Unstage all</div></div>");
            foreach (var e in staged)
                AppendChange(left, e, staged: true);
        }

        left.Append($"<div class=\"row label\"><div class=\"spacer\">CHANGES · {unstaged.Count}</div>");
        if (unstaged.Count > 0)
            left.Append($"<div class=\"btn\" style=\"height: 20dp; font-size: 10dp;\" {Markup.Act("stage-all")}>Stage all</div>");
        left.Append("</div>");
        foreach (var e in unstaged.Take(300))
            AppendChange(left, e, staged: false);
        if (staged.Count == 0 && unstaged.Count == 0)
            left.Append("<div class=\"dim\">Working tree clean.</div>");
        SetRml("cd-left", left.ToString());

        var right = new StringBuilder();
        if (_selectedChange is { } sel && _current is { } p)
        {
            var entry = s.Entries.FirstOrDefault(e => e.Path == sel.Path);
            if (IsImage(sel.Path))
            {
                // Unstaged compares the index with the file on disk; staged compares HEAD with the index. A rename is
                // only in HEAD under the name it had there.
                var code = entry is null ? 'M' : StatusCode(entry, sel.Staged);
                var head = "HEAD:" + (entry?.OrigPath ?? sel.Path);
                var working = Path.Combine(p.Info.Path, sel.Path);
                var before = code == 'A' ? default : Picture(p, sel.Staged ? head : ":" + sel.Path, null);
                var after = code == 'D' ? default
                    : sel.Staged ? Picture(p, ":" + sel.Path, null)
                    : File.Exists(working) ? Picture(p, null, working) : default;
                AppendImageDiff(right, before, after, code);
            }

            if (!IsImage(sel.Path) || _selectedDiff is { IsBinary: false, Hunks.Count: > 0 } && !IsLfsPointer(_selectedDiff))
                AppendDiff(right, _selectedDiff, sel.Staged, maxLines: 600, hunkButtons: true);
        }
        else
            right.Append("<div class=\"dim\">Pick a file to see its diff.</div>");
        SetRml("cd-right", right.ToString());
    }
}
