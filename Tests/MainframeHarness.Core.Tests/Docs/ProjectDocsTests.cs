using MainframeHarness.Core.Docs;

namespace MainframeHarness.Core.Tests.Docs;

public sealed class ProjectDocsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("harness-docs").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private void Write(string rel, string text)
    {
        var p = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    [Fact]
    public void FindsWorkflowPathsAndRootDocsThatExist()
    {
        Write(".agents/workflow.md", "---\nstate: memory/state.md\nmilestones: docs/missing.md\ndecisions: memory/decisions\nproposals:\n---\n# W");
        Write("memory/state.md", "# State");
        Write("memory/decisions/0001-a.md", "# A");
        Write("AGENTS.md", "# Agents");
        Write("docs/x.md", "# X");
        var docs = ProjectDocs.Find(_root);
        Assert.Equal(["State", "Decisions", "AGENTS.md", "docs"], docs.Select(d => d.Title));
        Assert.True(docs[1].IsFolder);
        Assert.True(docs[3].IsFolder);
    }

    [Fact]
    public void ListFolderSortsDescendingAndReadsTitles()
    {
        Write("d/0001-first.md", "---\na: b\n---\n# First one\n");
        Write("d/0010-tenth.md", "# Tenth\n");
        Write("d/0002-notitle.md", "text only");
        Write("d/skip.txt", "# no");
        var list = ProjectDocs.ListFolder(Path.Combine(_root, "d"));
        Assert.Equal(["Tenth", "0002-notitle", "First one"], list.Select(d => d.Title));
        Assert.Empty(ProjectDocs.ListFolder(Path.Combine(_root, "nope")));
    }
}
