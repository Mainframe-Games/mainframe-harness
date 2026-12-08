using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Docs;
using MainframeHarness.Core.Git;
using MainframeHarness.Core.Just;
using MainframeHarness.Core.Projects;
using MainframeHarness.Core.Workflow;

namespace MainframeHarness.Ui;

/// <summary>Everything the harness knows about one project; filled in the background, read on the main thread.</summary>
internal sealed class ProjectState(ProjectInfo info)
{
    public ProjectInfo Info { get; } = info;
    public GitClient Git { get; } = new(info.Path);
    public GitHubClient GitHub { get; } = new(info.Path);
    public GitStatus? Status { get; set; }
    public DateTime StatusTime { get; set; }
    public bool StatusLoading { get; set; }
    public IReadOnlyList<Commit> Recent { get; set; } = [];
    public PullRequest? PullRequest { get; set; }
    public IReadOnlyList<CheckRun> Checks { get; set; } = [];
    public DateTime PrTime { get; set; }
    public IReadOnlyList<JustRecipe> Recipes { get; set; } = [];
    public bool RecipesLoaded { get; set; }
    public WorkflowInfo? Workflow { get; set; }
    public IReadOnlyList<DocLink> Docs { get; set; } = [];
    public bool DocsLoaded { get; set; }
    public List<ClaudeSession> Sessions { get; } = [];
    public Dictionary<ClaudeSession, IReadOnlyList<TranscriptItem>> History { get; } = [];
    public int ActiveSession { get; set; } = -1;
    public IReadOnlyList<StoredSession> StoredSessions { get; set; } = [];

    /// <summary>Files dropped or pasted into the composer, not sent yet; their paths go with the next message.</summary>
    public List<string> Attachments { get; } = [];

    public ClaudeSession? Active => ActiveSession >= 0 && ActiveSession < Sessions.Count ? Sessions[ActiveSession] : null;

    public int ChangeCount => Status?.Entries.Count ?? 0;

    /// <summary>Opened folders need not be Git repositories; Git features stay off until one is initialized.</summary>
    public bool IsGit => ProjectScanner.IsRepo(Info.Path);
}
