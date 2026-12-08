using MainframeHarness.Core.Workflow;

namespace MainframeHarness.Core.Tests.Workflow;

public sealed class WorkflowTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("harness-wf").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private void Write(string rel, string text)
    {
        var p = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    private WorkflowInfo Setup()
    {
        Write(".agents/workflow.md", WorkflowFixtures.EngineWorkflow);
        Write("memory/context/current-state.md", "# State");
        Write("docs/design/future/a-planned.md", "# Proposal: A\n\n**Milestone:** M1 · **Status:** ⬜ planned · **Depends on:** x\n");
        Write("docs/design/future/b-done.md", "# B\n\n**Milestone:** D1 · **Status:** ✅ done (see x) ·\n");
        Write("docs/design/future/c-accepted.md", "# C\n\n**Status:** accepted (2026-12-08)\n");
        Write("docs/design/future/d-wip.md", "# D\n\n**Milestone:** x · **Status:** 🚧 Accepted by the owner ·\n");
        Write("docs/design/future/e-shipped.md", "# E\n**Status:** Shipped\n");
        Write("docs/design/future/f-super.md", "# F\n**Status:** superseded by x\n");
        Write("docs/design/future/g-draft.md", "# Proposal: G\n**Status:** draft\n");
        Write("docs/design/future/h-nostatus.md", "# H\nbody\n");
        return WorkflowInfo.Load(_root)!;
    }

    [Fact]
    public void NullWithoutWorkflow() => Assert.Null(WorkflowInfo.Load(_root));

    [Fact]
    public void ParsesSettingsAndGates()
    {
        var info = Setup();
        Assert.Equal("memory/decisions", info.Settings["decisions"]);
        Assert.Equal("numbered", info.Settings["decision_naming"]);
        Assert.Equal(7, info.Gates.Count);
        Assert.Equal("just build", info.Gates[0]);
        Assert.Equal("bash .agents/mainframe-workflow/scripts/check.sh", info.Gates[^1]);
        Assert.EndsWith("memory/context/current-state.md", info.StatePath);
        Assert.Null(info.MilestonesPath); // file absent
    }

    [Fact]
    public void ProposalsKeepOnlyOpenStatuses()
    {
        var info = Setup();
        Assert.Equal(["A", "G", "H"], info.Proposals.Select(p => p.Title));
        Assert.Equal("⬜ planned", info.Proposals[0].Status);
        Assert.Equal("", info.Proposals[2].Status);
    }

    [Fact]
    public void StageHeuristic()
    {
        var info = Setup();
        Assert.Equal(Stage.Start, WorkflowStage.Guess("main", info, false, false));
        Assert.Equal(Stage.Start, WorkflowStage.Guess(null, info, true, false));
        Assert.Equal(Stage.Ship, WorkflowStage.Guess("feature/x", info, true, true));
        Assert.Equal(Stage.Propose, WorkflowStage.Guess("feature/g-draft", info, true, false));
        Assert.Equal(Stage.Build, WorkflowStage.Guess("feature/x", info, true, false));
        Assert.Equal(Stage.Plan, WorkflowStage.Guess("feature/x", info, false, false));
    }
}
