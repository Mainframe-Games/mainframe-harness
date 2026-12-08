namespace MainframeHarness.Core.Workflow;

public enum Stage { Start, Propose, Plan, Build, Ship }

/// <summary>Guesses which workflow stage the work on a branch is in. Only a hint for the UI.</summary>
public static class WorkflowStage
{
    /// <summary>
    /// A deliberately simple heuristic, in order: an open PR is <see cref="Stage.Ship"/>; no branch, or main/master/trunk,
    /// is <see cref="Stage.Start"/>; a feature branch whose last segment equals the file name of a draft or proposed (or
    /// status-less) open proposal is <see cref="Stage.Propose"/>; any other feature branch with uncommitted changes is
    /// <see cref="Stage.Build"/>; a clean feature branch is <see cref="Stage.Plan"/> (just cut, nothing written yet).
    /// </summary>
    public static Stage Guess(string? branch, WorkflowInfo info, bool hasUncommittedChanges, bool hasOpenPr)
    {
        if (hasOpenPr)
            return Stage.Ship;
        if (string.IsNullOrWhiteSpace(branch) || branch is "main" or "master" or "trunk")
            return Stage.Start;
        var slug = branch[(branch.LastIndexOf('/') + 1)..];
        var drafting = info.Proposals.Any(p =>
            Path.GetFileNameWithoutExtension(p.Path).Equals(slug, StringComparison.OrdinalIgnoreCase)
            && (p.Status.Length == 0 || p.Status.Contains("draft", StringComparison.OrdinalIgnoreCase)
                || p.Status.Contains("proposed", StringComparison.OrdinalIgnoreCase)));
        if (drafting)
            return Stage.Propose;
        return hasUncommittedChanges ? Stage.Build : Stage.Plan;
    }
}
