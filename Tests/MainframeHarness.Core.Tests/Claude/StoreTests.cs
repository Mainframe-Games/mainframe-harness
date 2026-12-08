using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

[Collection("ClaudeStore")]
public sealed class StoreTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "harness-store-" + Guid.NewGuid().ToString("N"));
    private const string Cwd = "/Users/x/mainframe/mainframe-engine";

    public StoreTests() => ClaudeSessionStore.Root = root;

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
    }

    [Fact]
    public void Encoding()
    {
        Assert.Equal("-Users-x-mainframe-mainframe-engine", ClaudeSessionStore.ProjectFolder(Cwd));
        Assert.Equal("-Users-x-dev-demoify--claude-worktrees-a", ClaudeSessionStore.ProjectFolder("/Users/x/dev/demoify/.claude/worktrees/a/"));
    }

    private string Write(string id, DateTime when, params string[] lines)
    {
        var dir = Path.Combine(root, ClaudeSessionStore.ProjectFolder(Cwd));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, id + ".jsonl");
        File.WriteAllLines(path, lines);
        File.SetLastWriteTimeUtc(path, when);
        return path;
    }

    private const string Meta = """{"type":"user","isMeta":true,"message":{"role":"user","content":"Caveat: ignore"}}""";
    private const string Command = """{"type":"user","message":{"role":"user","content":"<command-name>/clear</command-name>"}}""";
    private const string Queue = """{"type":"queue-operation","operation":"enqueue"}""";
    private static string UserText(string t) => $$$"""{"type":"user","message":{"role":"user","content":[{"type":"text","text":"{{{t}}}"}]}}""";

    [Fact]
    public void ListsNewestFirstWithTitles()
    {
        Write("old", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), Queue, UserText("old one"));
        Write("new", new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), Queue, Meta, Command, "garbage", UserText("fix the build please"));
        Write("empty", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), Queue);
        var list = ClaudeSessionStore.List(Cwd);
        Assert.Equal(["new", "old", "empty"], list.Select(s => s.Id));
        Assert.Equal("fix the build please", list[0].Title);
        Assert.Equal("Session empty", list[2].Title);
        Assert.Single(ClaudeSessionStore.List(Cwd, 1));
        Assert.Empty(ClaudeSessionStore.List("/nope"));
    }

    [Fact]
    public void LoadsTranscript()
    {
        var path = Write("s", DateTime.UtcNow, Queue, Meta, Command, UserText("hello"), Fixtures.Text, Fixtures.ToolUse, Fixtures.ToolResultError, Fixtures.TodoWrite1, "garbage");
        var items = ClaudeSessionStore.LoadTranscript(path);
        Assert.Equal([TranscriptKind.User, TranscriptKind.Assistant, TranscriptKind.Tool, TranscriptKind.Plan], items.Select(i => i.Kind));
        Assert.Equal(ToolStatus.Error, items[2].ToolStatus);
        Assert.Equal(2, ClaudeSessionStore.LoadTranscript(path, 2).Count);
        Assert.Empty(ClaudeSessionStore.LoadTranscript(Path.Combine(root, "missing.jsonl")));

        var s = new ClaudeSession(new ClaudeSessionOptions { WorkingDirectory = Cwd });
        s.LoadHistory(items);
        Assert.Equal("hello", s.Title);
        Assert.Equal(4, s.Items.Count);
    }
}
