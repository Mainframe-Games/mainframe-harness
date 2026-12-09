using System.Text;
using MainframeHarness.Core.Git;

namespace MainframeHarness.Ui;

internal sealed partial class HarnessUi
{
    private (string Path, bool Staged)? _selectedChange;
    private FileDiff? _selectedDiff;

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

    /// <summary>Redraws the staged and unstaged lists; they live in the Git view's working-tree row.</summary>
    private void RenderChanges()
    {
        if (_gitViewOpen)
            RenderCommitDetail();
    }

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
            if (p == _current) RenderWorkflow();
        });
    }

    private void TickGit()
    {
        if (_current is { } p && (DateTime.UtcNow - p.PrTime).TotalSeconds > 60)
            RefreshPullRequest(p);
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
