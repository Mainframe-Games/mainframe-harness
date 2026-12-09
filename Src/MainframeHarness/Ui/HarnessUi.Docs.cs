using System.Text;
using MainframeHarness.Core.Docs;
using MainframeHarness.Core.Git;
using MainframeHarness.Core.Launch;
using MainframeHarness.Core.Workflow;

namespace MainframeHarness.Ui;

internal sealed partial class HarnessUi
{
    private readonly Launcher _launcher = new();
    private bool _docOpen;
    private string? _docPath;
    private readonly HashSet<string> _openFolders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<DocLink>> _folderCache = new(StringComparer.Ordinal);

    private void RegisterDocsActions(Action<string, Action<string?>> on)
    {
        on("open-doc", OpenDoc);
        on("toggle-folder", arg =>
        {
            if (arg is null) return;
            if (!_openFolders.Remove(arg))
            {
                _openFolders.Add(arg);
                if (!_folderCache.ContainsKey(arg))
                    _folderCache[arg] = ProjectDocs.ListFolder(arg);
            }

            RenderDocs();
        });
        on("doc-close", _ => CloseDoc());
        on("doc-vscode", _ => { if (_docPath is { } p) _ui.Run(() => _launcher.OpenInVsCodeAsync(p), r => ReportResult(r, null)); });
        on("doc-ask", _ =>
        {
            if (_docPath is null || CurrentPath is null) return;
            var rel = Path.GetRelativePath(CurrentPath, _docPath);
            CloseDoc();
            var input = GetElementById("composer-input");
            if (input is not null) { input.Value = $"About @{rel}: "; input.Focus(); }
        });
        on("run-gate", arg => { if (arg is not null) RunShellCommand(arg); });
        on("state-pending", _ => RunShellCommand("just state-pending"));
    }

    private void LoadDocsAndWorkflow(ProjectState project)
    {
        _openFolders.Clear();
        _folderCache.Clear();
        _ui.Run(() => Task.FromResult((ProjectDocs.Find(project.Info.Path), WorkflowInfo.Load(project.Info.Path))), r =>
        {
            project.Docs = r.Item1;
            project.Workflow = r.Item2;
            project.DocsLoaded = true;
            if (project == _current)
            {
                RenderDocs();
                RenderWorkflow();
            }
        });
    }

    private void RenderDocs()
    {
        var p = _current;
        var sb = new StringBuilder("<div class=\"label\">PINNED</div>");
        if (p is null || !p.DocsLoaded)
        {
            SetRml("side-docs", sb.Append("<div class=\"dim\">Loading…</div>").ToString());
            return;
        }

        foreach (var doc in p.Docs)
            AppendDoc(sb, doc, 0);
        if (p.Docs.Count == 0)
            sb.Append("<div class=\"dim\">No README, AGENTS.md or docs/ folder.</div>");
        sb.Append("<div class=\"dim small\" style=\"margin-top: 10dp;\">Docs open over the transcript; Ask Claude puts the file in the composer.</div>");
        SetRml("side-docs", sb.ToString());
    }

    private void AppendDoc(StringBuilder sb, DocLink doc, int depth)
    {
        var rel = CurrentPath is null ? doc.Path : Path.GetRelativePath(CurrentPath, doc.Path);
        var indent = depth * 14;
        if (doc.IsFolder)
        {
            var open = _openFolders.Contains(doc.Path);
            sb.Append($"<div class=\"doc-link row\" style=\"margin-left: {indent}dp;\" {Markup.Act("toggle-folder", doc.Path)}>{Markup.Icon("folder", "c-amber")}")
              .Append($"<div class=\"col\" style=\"margin-left: 8dp;\"><div>{Markup.E(doc.Title)} {(open ? "-" : "+")}</div><div class=\"mono small dim\">{Markup.E(rel)}</div></div></div>");
            if (open && _folderCache.TryGetValue(doc.Path, out var children))
            {
                foreach (var child in children.Take(60))
                    AppendDoc(sb, child, depth + 1);
            }

            return;
        }

        sb.Append($"<div class=\"doc-link row\" style=\"margin-left: {indent}dp;\" {Markup.Act("open-doc", doc.Path)}>{Markup.Icon("file")}")
          .Append($"<div class=\"col\" style=\"margin-left: 8dp;\"><div class=\"ellipsis\">{Markup.E(doc.Title)}</div><div class=\"mono small dim ellipsis\">{Markup.E(rel)}</div></div></div>");
    }

    private void OpenDoc(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            SetStatus($"Not found: {path}", error: true);
            return;
        }

        string rml;
        try
        {
            rml = MarkdownToRml.Convert(File.ReadAllText(path));
        }
        catch (IOException e)
        {
            SetStatus(e.Message, error: true);
            return;
        }

        _docPath = path;
        _docOpen = true;
        SetText("doc-title", CurrentPath is null ? path : Path.GetRelativePath(CurrentPath, path));
        _rmlCache.Remove("doc-view");
        SetRml("doc-view", rml);
        ApplyViewState();
    }

    private void CloseDoc()
    {
        if (!_docOpen)
            return;
        _docOpen = false;
        _docPath = null;
        ApplyViewState();
    }

    private void OpenLink(string href)
    {
        if (href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            _ui.Run(() => _launcher.OpenUrlAsync(href), r => ReportResult(r, null));
            return;
        }

        if (_docPath is null || href.StartsWith('#'))
            return;
        var target = href.Split('#')[0];
        var full = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(_docPath)!, Uri.UnescapeDataString(target)));
        if (full.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && File.Exists(full))
            OpenDoc(full);
        else if (File.Exists(full) || Directory.Exists(full))
            _ui.Run(() => _launcher.OpenFileAsync(full), r => ReportResult(r, null));
    }

    private void RenderWorkflow()
    {
        var p = _current;
        var sb = new StringBuilder();
        var wf = p?.Workflow;
        if (p is not null)
            AppendPullRequest(sb, p);
        if (p is null || wf is null)
        {
            sb.Append("<div class=\"dim\" style=\"line-height: 1.5;\">This project has no <span class=\"mono\">.agents/workflow.md</span>, so there is no workflow stage or gates to show.</div>");
            AppendRecipesHint(sb, p);
            SetRml("side-flow", sb.ToString());
            return;
        }

        var stage = WorkflowStage.Guess(p.Status?.Branch, wf, p.ChangeCount > 0, p.PullRequest is not null);
        sb.Append("<div class=\"label\">STAGE</div><div class=\"row\">");
        foreach (var s in Enum.GetValues<Stage>())
        {
            var cls = s < stage ? "past" : s == stage ? "now" : "";
            sb.Append($"<div class=\"stage {cls}\">{s}</div>");
        }

        sb.Append("</div>");

        sb.Append("<div class=\"label\" style=\"margin-top: 12dp;\">GATES · click to run</div>");
        foreach (var gate in wf.Gates)
            sb.Append($"<div class=\"gate row\" {Markup.Act("run-gate", gate)}>{Markup.Icon("play", "ic-sm c-green")}<div style=\"margin-left: 8dp;\" class=\"ellipsis\">{Markup.E(gate)}</div></div>");
        if (wf.Gates.Count == 0)
            sb.Append("<div class=\"dim\">No gates listed.</div>");

        sb.Append("<div class=\"card\"><div style=\"font-weight: bold; margin-bottom: 4dp;\">Waiting on you</div>");
        var open = wf.Proposals.Take(8).ToList();
        foreach (var proposal in open)
            sb.Append($"<div class=\"row hist\" {Markup.Act("open-doc", proposal.Path)}><div class=\"spacer ellipsis\">Proposal: {Markup.E(proposal.Title)}</div><div class=\"dim small\" style=\"flex: 0 0 auto; margin-left: 8dp;\">{Markup.E(Markup.Trim(proposal.Status.Trim(), 24)).Trim()}</div></div>");
        if (open.Count == 0)
            sb.Append("<div class=\"dim\">No open proposals.</div>");
        if (p.Info.HasJustfile && p.Recipes.Any(r => r.Name == "state-pending"))
            sb.Append($"<div class=\"btn\" style=\"margin: 8dp 0dp 0dp 0dp;\" {Markup.Act("state-pending")}>{Markup.Icon("list")}just state-pending</div>");
        sb.Append("</div>");
        if (wf.StatePath is { } state)
            sb.Append($"<div class=\"doc-link row\" {Markup.Act("open-doc", state)}>{Markup.Icon("file")}<div style=\"margin-left: 8dp;\">Current state</div></div>");
        if (wf.MilestonesPath is { } ms)
            sb.Append($"<div class=\"doc-link row\" {Markup.Act("open-doc", ms)}>{Markup.Icon("file")}<div style=\"margin-left: 8dp;\">Milestones</div></div>");
        SetRml("side-flow", sb.ToString());
    }

    /// <summary>The open pull request and its CI, the one thing the Git side panel showed that nothing else did.</summary>
    private static void AppendPullRequest(StringBuilder sb, ProjectState p)
    {
        if (p.PullRequest is not { } pr)
            return;
        var sum = CheckSummary.From(p.Checks);
        var cls = sum.Overall switch { "pass" => "c-green", "fail" => "c-red", "pending" => "c-amber", _ => "dim" };
        sb.Append($"<div class=\"card\" {Markup.Act("open-url", pr.Url)}><div class=\"row\"><div class=\"spacer ellipsis\" style=\"font-weight: bold;\">PR {pr.Number} · {Markup.E(pr.Title)}</div>")
          .Append($"<div class=\"{cls} small\">CI {Markup.E(sum.Overall)}</div></div>")
          .Append($"<div class=\"mono small dim\">{sum.Passed} passed · {sum.Failed} failed · {sum.Pending} pending</div>");
        foreach (var c in p.Checks.Take(8))
        {
            var mark = c.Bucket switch { "pass" => Markup.Ok, "fail" or "cancel" => Markup.Fail, "pending" => Markup.Pending, _ => "<span class=\"dim\">–</span>" };
            sb.Append($"<div class=\"mono small ellipsis\">{mark} {Markup.E(c.Name)}</div>");
        }

        sb.Append("</div>");
    }

    private static void AppendRecipesHint(StringBuilder sb, ProjectState? p)
    {
        if (p is { Recipes.Count: > 0 })
            sb.Append($"<div class=\"dim\" style=\"margin-top: 10dp;\">{p.Recipes.Count} just recipes: run them from the header.</div>");
    }
}
