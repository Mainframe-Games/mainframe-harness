using MainframeHarness.Core.Claude;
using MainframeHarness.Core.OpenUi;

namespace MainframeHarness.Core.Tests.Claude;

public class SessionTests
{
    private static ClaudeSession Feed(params string[] lines)
    {
        var s = new ClaudeSession(new ClaudeSessionOptions { WorkingDirectory = "/tmp/x" });
        foreach (var l in lines)
            s.HandleLine(l);
        return s;
    }

    // A fake claude that ignores the CLI's arguments and stays alive and silent until stdin closes. /bin/cat is not
    // one: it rejects -p and exits at once, and that exit holds the queue.
    private static readonly string SilentClaude = WriteSilentClaude();

    private static string WriteSilentClaude()
    {
        var path = Path.Combine(Path.GetTempPath(), "mfharness-silent-claude.sh");
        File.WriteAllText(path, "#!/bin/sh\nexec cat >/dev/null\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    [Fact]
    public void ContextAndUsageSurviveTheTurn()
    {
        var s = Feed(Fixtures.FullInit, Fixtures.ResultUsageLine, Fixtures.ResultOk);
        Assert.Null(s.Context);
        s.DrainChanges();
        Assert.Equal("acceptEdits", s.Context!.PermissionMode);
        Assert.Equal(["ponytail", "superpowers:brainstorming"], s.Context.Skills);
        Assert.Equal(200000, s.Usage!.ContextWindow);
    }

    [Fact]
    public void ContextTokensComeFromTheLastAssistantMessage()
    {
        // A result's usage is the whole turn added up, so it over-counts a turn that made several API calls.
        // What the context gauge needs is the newest request: that is the assistant message's own usage.
        var s = Feed(Fixtures.FullInit, Fixtures.TextWithUsage, Fixtures.ResultUsageLine);
        s.DrainChanges();
        Assert.Equal(29096, s.Usage!.ContextTokens);
        Assert.Equal(200000, s.Usage.ContextWindow);
    }

    [Fact]
    public void BackgroundBashIsMarked()
    {
        var s = Feed(Fixtures.BashBackground, Fixtures.BashUse);
        s.DrainChanges();
        var tools = s.Items.Where(i => i.Kind == TranscriptKind.Tool).ToList();
        Assert.True(tools[0].Background);
        Assert.False(tools[1].Background);
    }

    [Fact]
    public void ResumeIsAcknowledgedWithAResultThatIsNotATurn()
    {
        // --resume makes the CLI emit an empty result before the real turn; taking it for the end of the turn stops
        // the working indicator dead and lets a queued message go early.
        var s = Feed(Fixtures.ResultResumeAck);
        s.DrainChanges();
        Assert.Empty(s.Items);
        Assert.Equal(SessionState.Idle, s.State);
    }

    [Fact]
    public void AFailedResumeSaysWhyInsteadOfDyingQuietly()
    {
        // The CLI reports this one in "errors", not "result": without it the turn just stops with a 0s line.
        var s = Feed(Fixtures.ResultResumeFailed);
        s.DrainChanges();
        var error = s.Items.Single(i => i.Kind == TranscriptKind.Error);
        Assert.Equal("No conversation found with session ID: gone", error.Text);
        Assert.Equal(SessionState.NeedsYou, s.State);
    }

    [Fact]
    public void MessagesTypedWhileWorkingAreQueued()
    {
        // SilentClaude keeps the "process" alive and silent, so the session stays Working without a real CLI.
        using var s = new ClaudeSession(new ClaudeSessionOptions { ClaudePath = SilentClaude, WorkingDirectory = "/tmp" });
        s.Send("first");
        Assert.Equal(SessionState.Working, s.State);
        s.Send("second");
        s.Send("third");
        Assert.Equal(["second", "third"], s.Queued);

        s.HandleLine(Fixtures.ResultOk);
        s.DrainChanges();
        Assert.Equal(["third"], s.Queued);
        Assert.Equal(SessionState.Working, s.State);
    }

    [Fact]
    public void AQueueIsHeldWhenTheTurnEndsNeedingYou()
    {
        using var s = new ClaudeSession(new ClaudeSessionOptions { ClaudePath = SilentClaude, WorkingDirectory = "/tmp" });
        s.Send("first");
        s.Send("second");
        s.HandleLine(Fixtures.ResultDenied);
        s.DrainChanges();
        Assert.Equal(SessionState.NeedsYou, s.State);
        Assert.Equal(["second"], s.Queued);
        Assert.True(s.QueueHeld);

        // A later clean turn must not fire it behind the user's back.
        s.HandleLine(Fixtures.ResultOk);
        s.DrainChanges();
        Assert.Equal(["second"], s.Queued);
    }

    [Fact]
    public void BuildArgsGenerativeUi()
    {
        var prompt = OpenUiPrompt.Build(OuiLibrary.Harness);
        var on = ClaudeSession.BuildArgs(new ClaudeSessionOptions { AppendSystemPrompt = prompt }, "s1");
        var at = on.IndexOf("--append-system-prompt");
        Assert.True(at >= 0);
        Assert.Equal(prompt, on[at + 1]);
        Assert.Contains("--resume", on); // a resumed session is told again

        Assert.DoesNotContain("--append-system-prompt", ClaudeSession.BuildArgs(new ClaudeSessionOptions(), "s1"));
    }

    [Fact]
    public void OpenUiMessageQueuesMidTurn()
    {
        // A block's @ToAssistant goes the way a typed message does: queued while the turn runs (openui.md, rule 6).
        using var s = new ClaudeSession(new ClaudeSessionOptions { ClaudePath = SilentClaude, WorkingDirectory = "/tmp" });
        s.Send("first");
        var ui = new OuiInstance("root = Stack([Button(\"Ship it\")])");
        var button = (OuiComponent)((List<object?>)((OuiComponent)ui.Evaluate().Root!).Props["children"]!)[0]!;
        var open = OuiHost.Deliver(s, ui.Click(button));
        Assert.Empty(open);
        Assert.Equal(["Ship it"], s.Queued);
    }

    [Fact]
    public void AQueuedMessageCanBeDropped()
    {
        using var s = new ClaudeSession(new ClaudeSessionOptions { ClaudePath = SilentClaude, WorkingDirectory = "/tmp" });
        s.Send("first");
        s.Send("second");
        s.Unqueue(0);
        Assert.Empty(s.Queued);
    }

    [Fact]
    public void ItemsOnlyChangeInDrain()
    {
        var s = Feed(Fixtures.Init, Fixtures.Text);
        Assert.Empty(s.Items);
        Assert.Null(s.SessionId);
        Assert.Equal(2, s.DrainChanges());
        Assert.Single(s.Items);
        Assert.Equal("04a8bc69-31c8-4dce-8f41-746c826109cd", s.SessionId);
        Assert.Equal("claude-haiku-4-5-20251001", s.Model);
        Assert.True(s.Version >= 2);
        Assert.Equal(0, s.DrainChanges());
    }

    [Fact]
    public void TextAppendsOnlyWithinSameMessage()
    {
        var s = Feed(Fixtures.Thinking, Fixtures.Text, Fixtures.Text2, Fixtures.TextOtherMessage);
        s.DrainChanges();
        Assert.Equal(["hi there", "again"], s.Items.Select(i => i.Text));
    }

    [Fact]
    public void ToolLifecycle()
    {
        var s = Feed(Fixtures.ToolUse, Fixtures.BashUse, Fixtures.ToolResultError, Fixtures.ToolResultOk);
        s.DrainChanges();
        var write = s.Items[0];
        Assert.Equal("Write  /tmp/x/a.txt", write.ToolSummary);
        Assert.Equal(ToolStatus.Error, write.ToolStatus);
        Assert.Equal(ToolStatus.Ok, s.Items[1].ToolStatus);
        Assert.Equal("all green", s.Items[1].ToolOutput);
        Assert.Equal("Bash  just test", s.Items[1].ToolSummary);
    }

    [Fact]
    public void ToolOutputIsTrimmed()
    {
        var big = new string('z', 9000);
        var s = Feed(Fixtures.BashUse, $$$"""{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_02","content":"{{{big}}}"}]}}""");
        s.DrainChanges();
        Assert.InRange(s.Items[0].ToolOutput!.Length, 4000, 4001);
    }

    [Fact]
    public void TodoWriteUpdatesPlanInPlace()
    {
        var s = Feed(Fixtures.TodoWrite1, Fixtures.Text, Fixtures.TodoWrite2);
        s.DrainChanges();
        Assert.Single(s.Items, i => i.Kind == TranscriptKind.Plan);
        var plan = s.Items.Single(i => i.Kind == TranscriptKind.Plan);
        Assert.Equal([new PlanItem("Write file", "completed"), new PlanItem("Test", "in_progress")], plan.PlanItems);
    }

    [Fact]
    public void ResultIdleThenNeedsYouOnDenial()
    {
        var s = Feed(Fixtures.ResultOk);
        s.DrainChanges();
        Assert.Equal(SessionState.Idle, s.State);
        Assert.Equal(0.0378483m, s.TotalCostUsd);
        Assert.Equal(TranscriptKind.Result, s.Items[^1].Kind);
        Assert.Equal("2.5s · $0.0378", s.Items[^1].Text);

        s.HandleLine(Fixtures.ResultDenied);
        s.DrainChanges();
        Assert.Equal(SessionState.NeedsYou, s.State);
        Assert.Equal(["Write"], s.PendingPermissionTools);
    }

    [Fact]
    public void ErrorResultNeedsYouWithErrorItem()
    {
        var s = Feed(Fixtures.ResultError);
        s.DrainChanges();
        Assert.Equal(SessionState.NeedsYou, s.State);
        Assert.Contains(s.Items, i => i.Kind == TranscriptKind.Error && i.Text == "boom");
    }

    [Fact]
    public void ProcessExit()
    {
        var s = Feed();
        s.HandleEvent(new ProcessExitedEvent(null, 0, ""));
        s.DrainChanges();
        Assert.Equal(SessionState.Exited, s.State);

        var e = Feed();
        e.HandleEvent(new ProcessExitedEvent(null, 1, "bad flag"));
        e.DrainChanges();
        Assert.Equal(SessionState.Error, e.State);
        Assert.Equal("bad flag", e.Items[^1].Text);

        var stale = Feed();
        stale.HandleEvent(new ProcessExitedEvent(new object(), 1, "old"));
        stale.DrainChanges();
        Assert.Equal(SessionState.Idle, stale.State);
    }

    [Fact]
    public void SendFailureToStartGivesErrorAndTitle()
    {
        using var s = new ClaudeSession(new ClaudeSessionOptions { WorkingDirectory = "/tmp", ClaudePath = "/nonexistent/claude" });
        Assert.Equal("New session", s.Title);
        s.Send("  " + new string('a', 100));
        Assert.Equal(TranscriptKind.User, s.Items[0].Kind);
        Assert.Equal(61, s.Title.Length);
        Assert.Equal(SessionState.Error, s.State);
    }

    [Fact]
    public void ArgsAndUserLine()
    {
        var o = new ClaudeSessionOptions { PermissionMode = "plan", Model = "haiku", AllowedTools = ["Edit", "Bash(git *)"] };
        Assert.Equal(["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--permission-prompt-tool", "stdio", "--chrome", "--permission-mode", "plan",
            "--model", "haiku", "--resume", "abc", "--allowedTools", "Edit,Bash(git *)"], ClaudeSession.BuildArgs(o, "abc"));
        using var doc = System.Text.Json.JsonDocument.Parse(ClaudeSession.UserLine("a\"b"));
        Assert.Equal("a\"b", doc.RootElement.GetProperty("message").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal("user", doc.RootElement.GetProperty("type").GetString());
        Assert.Contains("--allow-dangerously-skip-permissions", ClaudeSession.BuildArgs(o with { AllowBypassPermissions = true }, null));
        Assert.DoesNotContain("--allow-dangerously-skip-permissions", ClaudeSession.BuildArgs(o, null));
    }

    [Fact]
    public async Task LiveSession()
    {
        if (Environment.GetEnvironmentVariable("HARNESS_LIVE_CLAUDE") != "1")
            return; // opt-in: starts the real claude and costs quota
        using var s = new ClaudeSession(new ClaudeSessionOptions { WorkingDirectory = Path.GetTempPath(), Model = "haiku" });
        s.Send("Reply with the word hi");
        var end = DateTime.UtcNow.AddSeconds(90);
        while (s.State == SessionState.Working && DateTime.UtcNow < end)
        {
            s.DrainChanges();
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        s.DrainChanges();
        Assert.Equal(SessionState.Idle, s.State);
        Assert.Contains(s.Items, i => i.Kind == TranscriptKind.Assistant);
        Assert.NotNull(s.SessionId);
    }
}
