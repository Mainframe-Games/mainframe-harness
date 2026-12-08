using System.Text;
using MainframeHarness.Core.Git;

namespace MainframeHarness.Ui;

internal sealed partial class HarnessUi
{
    private (string Path, bool Staged)? _selectedChange;
    private FileDiff? _selectedDiff;
    private DateTime _lastGitPanelRender;

    private void RegisterGitActions(Action<string, Action<string?>> on)
    {
        on("select-change", arg =>
        {
            if (arg is null) return;
            var staged = arg.StartsWith("S:", StringComparison.Ordinal);
            var path = arg[2..];
            _selectedChange = _selectedChange is { } s && s.Path == path && s.Staged == staged ? null : (path, staged);
            _selectedDiff = null;
            LoadSelectedDiff();
            RenderChanges();
        });
        on("stage-file", arg => GitWrite(g => g.StageAsync([arg!]), null));
        on("unstage-file", arg => GitWrite(g => g.UnstageAsync([arg!]), null));
        on("stage-all", _ =>
        {
            var paths = _current?.Status?.Entries.Where(e => e.IsUnstaged || e.IsUntracked).Select(e => e.Path).ToList();
            if (paths is { Count: > 0 }) GitWrite(g => g.StageAsync(paths), null);
        });
        on("unstage-all", _ =>
        {
            var paths = _current?.Status?.Entries.Where(e => e.IsStaged).Select(e => e.Path).ToList();
            if (paths is { Count: > 0 }) GitWrite(g => g.UnstageAsync(paths), null);
        });
        on("discard-file", arg => Confirm("Discard changes?",
            $"This throws away the uncommitted changes to {arg}. An untracked file is deleted. This cannot be undone.",
            "Discard", () => GitWrite(g => g.DiscardAsync([arg!]), "Discarded")));
        on("stage-hunk", arg => HunkAction(arg, stage: true));
        on("unstage-hunk", arg => HunkAction(arg, stage: false));
        on("commit", _ => Commit());
        on("push", _ => GitWrite(g => g.PushAsync(), "Pushed", refreshPr: true));
        on("open-pr", _ =>
        {
            if (_current is not { } p) return;
            if (p.PullRequest is { } pr) { _ui.Run(() => _launcher.OpenUrlAsync(pr.Url), r => ReportResult(r, null)); return; }
            SetStatus("Opening a pull request…");
            _ui.Run(() => p.GitHub.CreatePullRequestAsync(), r =>
            {
                if (r.Success) { SetStatus("Pull request opened: " + r.Output.Trim()); RefreshPullRequest(p); }
                else SetStatus(r.Message, error: true);
            });
        });
        on("open-url", arg => { if (arg is not null) _ui.Run(() => _launcher.OpenUrlAsync(arg), r => ReportResult(r, null)); });
    }

    private void Commit()
    {
        if (_current is not { } p) return;
        var box = GetElementById("commit-msg");
        var message = box?.Value?.Trim() ?? "";
        if (message.Length == 0) { SetStatus("Write a commit message first.", error: true); return; }
        if (p.Status?.Entries.Any(e => e.IsStaged) != true) { SetStatus("Nothing staged: stage files or hunks first.", error: true); return; }
        GitWrite(g => g.CommitAsync(message), "Committed", after: () => { if (box is not null) box.Value = ""; });
    }

    private void HunkAction(string? arg, bool stage)
    {
        if (_current is not { } p || _selectedDiff is not { } diff || !int.TryParse(arg, out var index) || index >= diff.Hunks.Count)
            return;
        var hunk = diff.Hunks[index];
        GitWrite(g => stage ? g.StageHunkAsync(diff, hunk) : g.UnstageHunkAsync(diff, hunk), stage ? "Hunk staged" : "Hunk unstaged");
    }

    /// <summary>Runs a git write, reports it, and refreshes status (and the open Git view).</summary>
    private void GitWrite(Func<GitClient, Task<GitResult>> write, string? success, bool refreshPr = false, Action? after = null)
    {
        if (_current is not { } p) return;
        _ui.Run(() => write(p.Git), r =>
        {
            if (r.Success) { if (success is not null) SetStatus(success); after?.Invoke(); }
            else SetStatus(r.Message.Length > 0 ? r.Message : r.CommandLine, error: true);
            RefreshStatus(p);
            RefreshRecent(p);
            LoadSelectedDiff();
            if (refreshPr) RefreshPullRequest(p);
            if (_gitViewOpen) RefreshGitView();
        });
    }

    private void LoadSelectedDiff()
    {
        if (_current is not { } p || _selectedChange is not { } sel) { _selectedDiff = null; return; }
        _ui.Run(() => p.Git.DiffAsync(sel.Path, sel.Staged), diffs =>
        {
            _selectedDiff = diffs.FirstOrDefault();
            RenderChanges();
        });
    }

    /// <summary>Redraws the staged/unstaged lists wherever they are showing.</summary>
    private void RenderChanges()
    {
        if (_gitViewOpen)
            RenderCommitDetail();
        else
            RenderGitPanel();
    }

    private void RefreshRecent(ProjectState p)
    {
        if (p.IsGit) RefreshRecentLog(p);
    }

    private void RefreshRecentLog(ProjectState p) =>
        _ui.Run(() => p.Git.LogAsync(6, allRefs: false), log => { p.Recent = log; if (p == _current) RenderGitPanel(); });

    private void RefreshPullRequest(ProjectState p)
    {
        p.PrTime = DateTime.UtcNow;
        if (!p.IsGit) return;
        _ui.Run(async () =>
        {
            var pr = await p.GitHub.CurrentPullRequestAsync().ConfigureAwait(false);
            var checks = pr is null ? [] : await p.GitHub.ChecksAsync(pr.Number).ConfigureAwait(false);
            return (pr, checks);
        }, r =>
        {
            p.PullRequest = r.pr;
            p.Checks = r.checks;
            RenderProjects();
            if (p == _current) { RenderGitPanel(); RenderWorkflow(); }
        });
    }

    private void TickGit()
    {
        if (_current is { } p && (DateTime.UtcNow - p.PrTime).TotalSeconds > 60)
            RefreshPullRequest(p);
        if ((DateTime.UtcNow - _lastGitPanelRender).TotalSeconds > 30)
            RenderGitPanel(); // relative times
    }

    private void RenderGitPanel()
    {
        _lastGitPanelRender = DateTime.UtcNow;
        var p = _current;
        var s = p?.Status;
        var sb = new StringBuilder();
        if (p is not null && !p.IsGit)
        {
            SetRml("side-git", $"<div class=\"empty-title\">This folder is not a Git repository.</div><div class=\"row\" style=\"justify-content: center;\"><div class=\"btn\" {Markup.Act("git-init")}>{Markup.Icon("branch")}Initialize Git</div></div>");
            return;
        }

        if (p is null || s is null)
        {
            SetRml("side-git", "<div class=\"dim\">Reading git status…</div>");
            return;
        }

        var track = s.Upstream is null ? "no upstream" : $"{Markup.AheadBehind(s.Ahead, s.Behind)} · {s.Upstream}";
        sb.Append($"<div class=\"row\"><div class=\"mono c-amber spacer ellipsis\">{Markup.E(s.IsDetached ? "detached HEAD" : s.Branch)}</div><div class=\"mono small dim\">{Markup.E(track)}</div></div>");

        var staged = s.Entries.Where(e => e.IsStaged).ToList();
        var unstaged = s.Entries.Where(e => e.IsUnstaged || e.IsUntracked).ToList();
        if (staged.Count > 0)
        {
            sb.Append($"<div class=\"row label\"><div class=\"spacer\">STAGED · {staged.Count}</div><div class=\"btn\" style=\"height: 20dp; font-size: 10dp;\" {Markup.Act("unstage-all")}>Unstage all</div></div>");
            foreach (var e in staged)
                AppendChange(sb, e, staged: true);
        }

        sb.Append($"<div class=\"row label\"><div class=\"spacer\">CHANGES · {unstaged.Count}</div>");
        if (unstaged.Count > 0)
            sb.Append($"<div class=\"btn\" style=\"height: 20dp; font-size: 10dp;\" {Markup.Act("stage-all")}>Stage all</div>");
        sb.Append("</div>");
        foreach (var e in unstaged.Take(300))
            AppendChange(sb, e, staged: false);
        if (unstaged.Count == 0 && staged.Count == 0)
            sb.Append("<div class=\"dim\">Working tree clean.</div>");

        // Pull request and CI
        if (p.PullRequest is { } pr)
        {
            var sum = CheckSummary.From(p.Checks);
            var cls = sum.Overall switch { "pass" => "c-green", "fail" => "c-red", "pending" => "c-amber", _ => "dim" };
            sb.Append($"<div class=\"card\" {Markup.Act("open-url", pr.Url)}><div class=\"row\"><div class=\"spacer ellipsis\" style=\"font-weight: bold;\">PR {pr.Number} · {Markup.E(pr.Title)}</div><div class=\"{cls} small\">CI {Markup.E(sum.Overall)}</div></div>");
            sb.Append($"<div class=\"mono small dim\">{sum.Passed} passed · {sum.Failed} failed · {sum.Pending} pending</div>");
            foreach (var c in p.Checks.Take(8))
            {
                var mark = c.Bucket switch { "pass" => Markup.Ok, "fail" or "cancel" => Markup.Fail, "pending" => Markup.Pending, _ => "<span class=\"dim\">–</span>" };
                sb.Append($"<div class=\"mono small ellipsis\">{mark} {Markup.E(c.Name)}</div>");
            }

            sb.Append("</div>");
        }

        sb.Append($"<div class=\"row label\" style=\"margin-top: 8dp;\"><div class=\"spacer\">HISTORY · {Markup.E(s.Branch ?? "HEAD")}</div><div class=\"md-link\" {Markup.Act("show-git-view")}>Graph, branches, worktrees</div></div>");
        foreach (var c in p.Recent)
            sb.Append($"<div class=\"hist row\" {Markup.Act("show-git-view")}><div class=\"ring\"></div><div class=\"spacer ellipsis\">{Markup.E(c.Subject)}</div><div class=\"mono small dim\" style=\"margin-left: 8dp;\">{c.ShortSha}</div></div>");
        SetRml("side-git", sb.ToString());
    }

    private void AppendChange(StringBuilder sb, StatusEntry e, bool staged)
    {
        var code = staged ? e.Index : e.IsUntracked ? 'A' : e.WorkTree;
        if (e.IsConflicted) code = 'U';
        var color = code switch { 'A' => "c-green", 'D' => "c-red", 'U' => "c-pink", 'R' => "c-violet", _ => "c-amber" };
        var key = (staged ? "S:" : "W:") + e.Path;
        var isSel = _selectedChange is { } sel && sel.Path == e.Path && sel.Staged == staged;
        sb.Append($"<div class=\"change row{(isSel ? " sel" : "")}\" {Markup.Act("select-change", key)}>")
          .Append($"<div class=\"st {color}\">{code}</div><div class=\"path spacer ellipsis\">{Markup.E(e.Path)}</div>");
        if (staged)
            sb.Append($"<div class=\"btn icon-only\" style=\"height: 20dp;\" title=\"Unstage\" {Markup.Act("unstage-file", e.Path)}>{Markup.Icon("x", "ic-sm")}</div>");
        else
        {
            sb.Append($"<div class=\"btn icon-only\" style=\"height: 20dp;\" title=\"Discard changes\" {Markup.Act("discard-file", e.Path)}>{Markup.Icon("trash", "ic-sm c-red")}</div>");
            sb.Append($"<div class=\"btn icon-only\" style=\"height: 20dp;\" title=\"Stage\" {Markup.Act("stage-file", e.Path)}>{Markup.Icon("plus", "ic-sm c-green")}</div>");
        }

        sb.Append("</div>");
    }

    private static void AppendDiff(StringBuilder sb, FileDiff? diff, bool staged, int maxLines, bool hunkButtons)
    {
        sb.Append("<div class=\"diff\">");
        if (diff is null)
            sb.Append("<div class=\"dim\">Loading diff…</div>");
        else if (diff.IsBinary)
            sb.Append("<div class=\"dim\">Binary file.</div>");
        else
        {
            var lines = 0;
            for (var h = 0; h < diff.Hunks.Count && lines < maxLines; h++)
            {
                var hunk = diff.Hunks[h];
                sb.Append($"<div class=\"hunk-head row\"><div class=\"spacer ellipsis\">{Markup.E(hunk.Header)}</div>");
                if (hunkButtons)
                    sb.Append(staged
                        ? $"<div class=\"btn\" {Markup.Act("unstage-hunk", h.ToString(System.Globalization.CultureInfo.InvariantCulture))}>Unstage hunk</div>"
                        : $"<div class=\"btn\" {Markup.Act("stage-hunk", h.ToString(System.Globalization.CultureInfo.InvariantCulture))}>Stage hunk</div>");
                sb.Append("</div>");
                foreach (var line in hunk.Lines)
                {
                    if (++lines > maxLines) break;
                    var (cls, prefix) = line.Kind switch
                    {
                        DiffLineKind.Add => (" add", "+"),
                        DiffLineKind.Remove => (" del", "-"),
                        DiffLineKind.NoNewline => (" dim", "\\"),
                        _ => ("", " "),
                    };
                    sb.Append($"<div class=\"dl{cls}\">{Markup.E(prefix + line.Text)}</div>");
                }
            }

            if (lines >= maxLines)
                sb.Append("<div class=\"dim\">… diff truncated</div>");
            if (diff.Hunks.Count == 0)
                sb.Append("<div class=\"dim\">No textual changes.</div>");
        }

        sb.Append("</div>");
    }

    private void OpenGitHub(string? sha)
    {
        if (_current is not { } p) return;
        _ui.Run(() => p.Git.RemoteWebUrlAsync(), web =>
        {
            if (web is null) { SetStatus("No GitHub remote (origin) for this project.", error: true); return; }
            var url = sha is null ? web : GitHubUrls.CommitUrl(web, sha);
            _ui.Run(() => _launcher.OpenUrlAsync(url), r => ReportResult(r, null));
        });
    }
}
