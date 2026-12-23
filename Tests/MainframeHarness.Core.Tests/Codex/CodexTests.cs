using System.Diagnostics;
using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Codex;
using MainframeHarness.Core.Settings;

namespace MainframeHarness.Core.Tests.Codex;

/// <summary>Sessions against fake-codex.sh: a real child process, the real handshake, scripted turns.</summary>
public sealed class CodexTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("mfharness-codex").FullName;
    private readonly string codex;

    public CodexTests()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the fake codex is a shell script");
        codex = Path.Combine(dir, "codex");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Codex", "fake-codex.sh"), codex);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(codex, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public void Dispose() => Directory.Delete(dir, recursive: true);

    private CodexSession Session(string? model = null, string? mode = null, string? resume = null) =>
        new(new CodexSessionOptions { WorkingDirectory = dir, CodexPath = codex, Model = model, PermissionMode = mode, ResumeSessionId = resume });

    private static void Until(CodexSession s, Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            s.DrainChanges();
            if (done())
                return;
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"Timed out in {s.State}: {string.Join(" | ", s.Items.Select(i => i.Kind + " " + i.Text))}");
            Thread.Sleep(5);
        }
    }

    private string Sent(string method) => File.ReadLines(codex + ".log").Last(l => l.Contains($"\"method\":\"{method}\"", StringComparison.Ordinal));

    [Fact]
    public void SendStartsAThreadInTheFolder()
    {
        using var s = Session(model: "gpt-b", mode: "plan");
        s.Send("hi");
        Until(s, () => s.State == SessionState.Idle);
        Assert.Equal("thr_1", s.SessionId);
        Assert.Equal("gpt-b", s.Model);
        Assert.Contains($"\"cwd\":\"{dir}\"", Sent("thread/start"), StringComparison.Ordinal);
        Assert.Contains("\"model\":\"gpt-b\"", Sent("thread/start"), StringComparison.Ordinal);
        Assert.Contains("\"approvalPolicy\":\"on-request\"", Sent("turn/start"), StringComparison.Ordinal);
        Assert.Contains("\"sandboxPolicy\":{\"type\":\"readOnly\"}", Sent("turn/start"), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAnswerIsStreamedOnceWithoutSubagentsOrACost()
    {
        using var s = Session();
        s.Send("hi");
        Until(s, () => s.State == SessionState.Idle);
        Assert.Equal(["User hi", "Assistant Hello", "Result 2.0s · 1.0k in · 50 out"], s.Items.Select(i => $"{i.Kind} {i.Text}"));
        Assert.Equal(1000, s.Usage!.ContextTokens);
        Assert.Equal(200000, s.Usage.ContextWindow);
    }

    [Theory]
    [InlineData(false, "accept")]
    [InlineData(true, "acceptForSession")]
    public void AllowAcceptsTheCommand(bool always, string decision)
    {
        using var s = Session();
        s.Send("run it");
        Until(s, () => s.PendingPermissions.Count == 1);
        var ask = s.PendingPermissions[0];
        Assert.Equal(SessionState.NeedsYou, s.State);
        Assert.Equal("Bash  /bin/zsh -lc 'git push'", ToolSummaries.Describe(ask.ToolName, ask.Input));
        Assert.True(ask.CanAlwaysAllow);
        s.AnswerPermission(ask.RequestId, allow: true, always);
        Until(s, () => s.State == SessionState.Idle);
        Assert.Contains($"{{\"id\":\"ask-7\",\"result\":{{\"decision\":\"{decision}\"}}}}", File.ReadAllText(codex + ".log"), StringComparison.Ordinal);
        var tool = Assert.Single(s.Items, i => i.Kind == TranscriptKind.Tool);
        Assert.Equal(("Bash  git push", ToolStatus.Ok, "pushed"), (tool.ToolSummary, tool.ToolStatus, tool.ToolOutput));
    }

    [Fact]
    public void DenyDeclinesTheCommand()
    {
        using var s = Session();
        s.Send("run it");
        Until(s, () => s.PendingPermissions.Count == 1);
        s.AnswerPermission(s.PendingPermissions[0].RequestId, allow: false);
        Until(s, () => s.State == SessionState.Idle);
        Assert.Contains("\"decision\":\"decline\"", File.ReadAllText(codex + ".log"), StringComparison.Ordinal);
        Assert.Equal(ToolStatus.Error, s.Items.Single(i => i.Kind == TranscriptKind.Tool).ToolStatus);
    }

    [Fact]
    public void AResolvedPromptIsRemoved()
    {
        using var s = Session();
        s.Send("run it");
        Until(s, () => s.PendingPermissions.Count == 1);
        s.HandleLine("{\"method\":\"serverRequest/resolved\",\"params\":{\"threadId\":\"thr_1\",\"requestId\":\"ask-7\"}}");
        s.DrainChanges();
        Assert.Empty(s.PendingPermissions);
        Assert.Equal(SessionState.Working, s.State);
    }

    [Fact]
    public void AMessageMidTurnWaits()
    {
        using var s = Session();
        s.Send("run it");
        Until(s, () => s.PendingPermissions.Count == 1);
        s.Send("then this");
        Assert.Equal(["then this"], s.Queued);
        s.AnswerPermission(s.PendingPermissions[0].RequestId, allow: true);
        Until(s, () => s.Queued.Count == 0 && s.State == SessionState.Idle);
        Assert.Equal(["run it", "then this"], s.Items.Where(i => i.Kind == TranscriptKind.User).Select(i => i.Text));
    }

    [Fact]
    public void StopBeforeTheTurnHasANameStillStopsIt()
    {
        using var s = Session();
        s.Send("wait");
        s.Interrupt(); // the handshake has not even started
        Until(s, () => s.State == SessionState.Idle);
        Assert.Contains("\"turnId\":\"turn_1\"", Sent("turn/interrupt"), StringComparison.Ordinal);
    }

    [Fact]
    public void AStoppedCommandDoesNotStayRunning()
    {
        using var s = Session();
        s.Send("wait");
        Until(s, () => s.Items.Any(i => i.Kind == TranscriptKind.Tool));
        s.Interrupt();
        Until(s, () => s.State == SessionState.Idle);
        Assert.Equal(ToolStatus.Error, s.Items.Single(i => i.Kind == TranscriptKind.Tool).ToolStatus);
    }

    [Fact]
    public void AMissingLoginOffersOne()
    {
        using var s = Session();
        s.Send("log in");
        Until(s, () => s.State == SessionState.NeedsYou);
        Assert.True(AuthError.NeedsLogin(s.Items, s.Items.Count - 1));
    }

    [Fact]
    public void AnUnknownRequestIsRefusedAndSaidSo()
    {
        using var s = Session();
        s.Send("wait");
        Until(s, () => s.SessionId is not null);
        s.HandleLine("{\"method\":\"item/permissions/requestApproval\",\"id\":9,\"params\":{\"threadId\":\"thr_1\",\"permissions\":{\"network\":{\"enabled\":true}}}}");
        s.DrainChanges();
        Assert.Empty(s.PendingPermissions);
        Assert.Contains("refused", s.Items[^1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ANewModelAndModeApplyWithoutARestart()
    {
        using var s = Session();
        s.Send("hi");
        Until(s, () => s.State == SessionState.Idle);
        s.UpdateOptions(s.Options with { Model = "gpt-b", PermissionMode = "auto" });
        s.Send("again");
        Until(s, () => s.State == SessionState.Idle);
        Assert.Equal("gpt-b", s.Model);
        Assert.Contains("\"type\":\"workspaceWrite\"", Sent("turn/start"), StringComparison.Ordinal);
        Assert.Single(File.ReadLines(codex + ".log"), l => l.Contains("\"method\":\"initialize\"", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyBypassLeavesTheSandbox()
    {
        foreach (var mode in new[] { null, "auto", "acceptEdits", "default", "manual", "plan", "dontAsk", "something new" })
            Assert.NotEqual("dangerFullAccess", CodexSession.Permissions(mode).Sandbox);
        Assert.Equal(("never", "dangerFullAccess"), CodexSession.Permissions("bypassPermissions"));
    }

    [Fact]
    public async Task ASavedTabKeepsItsAgent()
    {
        var tab = SavedTab.Parse(new SavedTab("thr_1", "/w/tree", true).ToString());
        Assert.Equal(new SavedTab("thr_1", "/w/tree", true), tab);
        var history = await CodexClient.TranscriptAsync(codex, tab.Id);
        Assert.Equal(["Two plus two?", "Four."], history.Select(i => i.Text));
        using var s = Session(resume: tab.Id);
        s.Send("hi");
        Until(s, () => s.State == SessionState.Idle);
        Assert.Contains("\"threadId\":\"thr_1\"", Sent("thread/resume"), StringComparison.Ordinal);
    }

    [Fact]
    public void OldSavedTabsAreClaude()
    {
        Assert.Equal(new SavedTab("0a1b", null, false), SavedTab.Parse("0a1b"));
        Assert.Equal(new SavedTab("0a1b", "/w/tree", false), SavedTab.Parse("0a1b\t/w/tree"));
        Assert.Equal("0a1b\t/w/tree", new SavedTab("0a1b", "/w/tree", false).ToString());
    }

    [Fact]
    public async Task TheCatalogNamesThePlanAndTheModels()
    {
        var c = await CodexClient.CatalogAsync(codex);
        Assert.Equal("Plus", c.Account);
        Assert.Equal(["GPT A", "GPT B"], c.Models.Select(m => m.Name));
        Assert.True(c.Models[0].IsDefault);
    }

    [Fact]
    public async Task NoCodexNoModels()
    {
        var c = await CodexClient.CatalogAsync(Path.Combine(dir, "no-such-codex"));
        Assert.False(c.Installed);
        Assert.Empty(c.Models);
    }

    [Fact]
    public async Task NoAccountAsksForLogin()
    {
        await File.WriteAllTextAsync(codex + ".loggedout", "", TestContext.Current.CancellationToken);
        var c = await CodexClient.CatalogAsync(codex);
        Assert.True(c.Installed);
        Assert.Null(c.Account);
        Assert.Empty(c.Models);
    }
}
