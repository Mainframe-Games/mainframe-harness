using System.Text.Json;
using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

public class ParserAndSummaryTests
{
    [Fact]
    public void Init()
    {
        var e = Assert.IsType<SystemInitEvent>(StreamJsonParser.Parse(Fixtures.Init));
        Assert.Equal("04a8bc69-31c8-4dce-8f41-746c826109cd", e.SessionId);
        Assert.Equal("claude-haiku-4-5-20251001", e.Model);
    }

    [Fact]
    public void InitContext()
    {
        var e = Assert.IsType<SystemInitEvent>(StreamJsonParser.Parse(Fixtures.FullInit));
        Assert.Equal("acceptEdits", e.Context.PermissionMode);
        Assert.Equal("2.1.267", e.Context.Version);
        Assert.Equal(["ponytail", "superpowers:brainstorming"], e.Context.Skills);
        Assert.Equal(["superpowers"], e.Context.Plugins);
        Assert.Equal(["/tmp/x/memory/"], e.Context.MemoryPaths);
        Assert.Equal(("claude.ai Sentry", "needs-auth"), (e.Context.McpServers[1].Name, e.Context.McpServers[1].Status));
    }

    [Fact]
    public void InitWithoutContextFields()
    {
        var e = Assert.IsType<SystemInitEvent>(StreamJsonParser.Parse(Fixtures.Init));
        Assert.Equal("/tmp/x", e.Context.Cwd);
        Assert.Empty(e.Context.Skills);
        Assert.Empty(e.Context.McpServers);
        Assert.Empty(e.Context.MemoryPaths);
    }

    [Fact]
    public void AssistantTextAndToolUse()
    {
        var t = Assert.IsType<AssistantEvent>(StreamJsonParser.Parse(Fixtures.Text));
        Assert.Equal("msg_A", t.MessageId);
        Assert.Equal("hi", Assert.IsType<TextBlock>(Assert.Single(t.Blocks)).Text);
        var u = Assert.IsType<AssistantEvent>(StreamJsonParser.Parse(Fixtures.ToolUse));
        var tool = Assert.IsType<ToolUseBlock>(Assert.Single(u.Blocks));
        Assert.Equal(("toolu_01", "Write"), (tool.Id, tool.Name));
        Assert.Equal("/tmp/x/a.txt", tool.Input.GetProperty("file_path").GetString());
        Assert.IsType<ThinkingBlock>(Assert.Single(Assert.IsType<AssistantEvent>(StreamJsonParser.Parse(Fixtures.Thinking)).Blocks));
    }

    [Fact]
    public void ToolResults()
    {
        var err = Assert.IsType<UserEvent>(StreamJsonParser.Parse(Fixtures.ToolResultError));
        var r = Assert.IsType<ToolResultBlock>(Assert.Single(err.Blocks));
        Assert.True(r.IsError);
        Assert.Equal("toolu_01", r.ToolUseId);
        var ok = Assert.IsType<ToolResultBlock>(Assert.Single(Assert.IsType<UserEvent>(StreamJsonParser.Parse(Fixtures.ToolResultOk)).Blocks));
        Assert.False(ok.IsError);
        Assert.Equal("all green", ok.Content);
    }

    [Fact]
    public void Results()
    {
        var ok = Assert.IsType<ResultEvent>(StreamJsonParser.Parse(Fixtures.ResultOk));
        Assert.False(ok.IsError);
        Assert.Equal(2500, ok.DurationMs);
        Assert.Equal(0.0378483m, ok.TotalCostUsd);
        var denied = Assert.IsType<ResultEvent>(StreamJsonParser.Parse(Fixtures.ResultDenied));
        Assert.Equal(["Write", "Write"], denied.PermissionDenials.Select(d => d.ToolName));
        Assert.True(Assert.IsType<ResultEvent>(StreamJsonParser.Parse(Fixtures.ResultError)).IsError);
    }

    [Fact]
    public void ResultUsageIsParsed()
    {
        var u = Assert.IsType<ResultEvent>(StreamJsonParser.Parse(Fixtures.ResultUsageLine)).Usage;
        Assert.NotNull(u);
        Assert.Equal(120020, u.ContextTokens);
        Assert.Equal(200000, u.ContextWindow);
        Assert.Equal(900, u.Output);
        Assert.Equal(0, Assert.IsType<ResultEvent>(StreamJsonParser.Parse(Fixtures.ResultNoWindow)).Usage!.ContextWindow);
        Assert.Null(Assert.IsType<ResultEvent>(StreamJsonParser.Parse(Fixtures.ResultOk)).Usage);
    }

    [Theory]
    [InlineData(Fixtures.RateLimit)]
    [InlineData(Fixtures.Garbage)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("[1]")]
    [InlineData("""{"type":"assistant","message":5}""")]
    [InlineData("""{"type":"result","total_cost_usd":"x","duration_ms":"y"}""")]
    [InlineData("""{"type":"system","subtype":"hook_started"}""")]
    public void UnknownAndGarbageNeverThrow(string line)
    {
        var e = StreamJsonParser.Parse(line);
        Assert.True(e is null or ResultEvent);
    }

    [Fact]
    public void StringContentFromStoredFile()
    {
        var u = Assert.IsType<UserEvent>(StreamJsonParser.Parse("""{"type":"user","message":{"role":"user","content":"hello"},"isMeta":true}"""));
        Assert.True(u.IsMeta);
        Assert.Equal("hello", Assert.IsType<TextBlock>(Assert.Single(u.Blocks)).Text);
    }

    private static string Describe(string tool, string json)
    {
        using var doc = JsonDocument.Parse(json);
        return ToolSummaries.Describe(tool, doc.RootElement);
    }

    [Fact]
    public void Summaries()
    {
        Assert.Equal("Bash  just test", Describe("Bash", """{"command":"just test\nmore"}"""));
        Assert.Equal("Edit  src/x.cs", Describe("Edit", """{"file_path":"src/x.cs","old_string":"a"}"""));
        Assert.Equal("Read  p", Describe("Read", """{"file_path":"p"}"""));
        Assert.Equal("Write  w", Describe("Write", """{"file_path":"w"}"""));
        Assert.Equal("MultiEdit  m", Describe("MultiEdit", """{"file_path":"m"}"""));
        Assert.Equal("Grep  foo", Describe("Grep", """{"pattern":"foo","path":"."}"""));
        Assert.Equal("Glob  **/*.cs", Describe("Glob", """{"pattern":"**/*.cs"}"""));
        Assert.Equal("WebFetch  http://a", Describe("WebFetch", """{"url":"http://a","prompt":"x"}"""));
        Assert.Equal("WebSearch  q", Describe("WebSearch", """{"query":"q"}"""));
        Assert.Equal("Agent  find it", Describe("Agent", """{"description":"find it","prompt":"long"}"""));
        Assert.Equal("TodoWrite  2 items", Describe("TodoWrite", """{"todos":[{},{}]}"""));
        Assert.Equal("mcp__x__y  first", Describe("mcp__x__y", """{"n":1,"a":"first","b":"second"}"""));
        Assert.Equal("Odd", Describe("Odd", "5"));
        Assert.EndsWith("…", Describe("Bash", $$"""{"command":"{{new string('a', 300)}}"}"""));
    }
}
