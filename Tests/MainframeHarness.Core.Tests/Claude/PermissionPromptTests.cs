using System.Text.Json;
using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

public class PermissionPromptTests
{
    private static ClaudeSession Feed(params string[] lines)
    {
        var s = new ClaudeSession(new ClaudeSessionOptions { WorkingDirectory = "/tmp/x" });
        foreach (var l in lines)
            s.HandleLine(l);
        s.DrainChanges();
        return s;
    }

    [Fact]
    public void ParsesCanUseTool()
    {
        var r = Assert.IsType<PermissionRequestEvent>(StreamJsonParser.Parse(Fixtures.PermissionRequest));
        Assert.Equal("9a445e2d-4d07-4cdc-82e9-1cd95f0ae4b9", r.RequestId);
        Assert.Equal("Write", r.ToolName);
        Assert.Equal("/tmp/x/hello.txt", r.Input.GetProperty("file_path").GetString());
        Assert.Equal("hello.txt", r.Description);
        Assert.True(r.CanAlwaysAllow);
        Assert.False(Assert.IsType<PermissionRequestEvent>(StreamJsonParser.Parse(Fixtures.PermissionRequestBash)).CanAlwaysAllow);
        Assert.Equal("r2", Assert.IsType<PermissionCancelEvent>(StreamJsonParser.Parse(Fixtures.PermissionCancel)).RequestId);
        // An interrupt request is a control_request too, but not one that needs an answer from the user.
        Assert.Null(StreamJsonParser.Parse("""{"type":"control_request","request_id":"x","request":{"subtype":"interrupt"}}"""));
    }

    [Fact]
    public void ARequestPausesTheTurnUntilAnswered()
    {
        var s = Feed(Fixtures.PermissionRequest, Fixtures.PermissionRequestBash);
        Assert.Equal(SessionState.NeedsYou, s.State);
        Assert.True(s.InTurn);
        Assert.Equal(2, s.PendingPermissions.Count);

        // Typing while Claude waits on a prompt queues, like typing while it works.
        s.Send("also do y");
        Assert.Equal(["also do y"], s.Queued);

        s.AnswerPermission("9a445e2d-4d07-4cdc-82e9-1cd95f0ae4b9", allow: true);
        Assert.Equal(SessionState.NeedsYou, s.State);
        s.AnswerPermission("unknown", allow: true);
        Assert.Single(s.PendingPermissions);
        s.AnswerPermission("r2", allow: false);
        Assert.Empty(s.PendingPermissions);
        Assert.True(s.InTurn);
    }

    [Fact]
    public void CancelAndResultClearPrompts()
    {
        var s = Feed(Fixtures.PermissionRequestBash, Fixtures.PermissionCancel);
        Assert.Empty(s.PendingPermissions);

        s = Feed(Fixtures.PermissionRequest);
        s.HandleLine(Fixtures.ResultOk);
        s.DrainChanges();
        Assert.Empty(s.PendingPermissions);
        Assert.Equal(SessionState.Idle, s.State);
    }

    [Fact]
    public void ADenyAnsweredHereDoesNotAskAgainAtTheEnd()
    {
        // Real CLI 2.1.267: a call denied through the prompt is also listed in the result's permission_denials.
        var s = Feed(Fixtures.PermissionRequest);
        s.AnswerPermission("9a445e2d-4d07-4cdc-82e9-1cd95f0ae4b9", allow: false);
        s.HandleLine("""{"type":"result","subtype":"success","is_error":false,"num_turns":2,"duration_ms":10,"session_id":"s1","total_cost_usd":0.01,"permission_denials":[{"tool_name":"Write","tool_use_id":"toolu_017CJpdFdGNHs9bD4GmqY2U6","tool_input":{}}]}""");
        s.DrainChanges();
        Assert.Empty(s.PendingPermissionTools);
        Assert.Equal(SessionState.Idle, s.State);
    }

    [Fact]
    public void ResponseLines()
    {
        var r = Assert.IsType<PermissionRequestEvent>(StreamJsonParser.Parse(Fixtures.PermissionRequest));

        var allow = Answer(ClaudeSession.PermissionResponseLine(r, allow: true, always: false, interrupt: false));
        Assert.Equal("allow", allow.GetProperty("behavior").GetString());
        Assert.Equal("hi", allow.GetProperty("updatedInput").GetProperty("content").GetString());
        Assert.False(allow.TryGetProperty("updatedPermissions", out _));

        var always = Answer(ClaudeSession.PermissionResponseLine(r, allow: true, always: true, interrupt: false));
        Assert.Equal("acceptEdits", always.GetProperty("updatedPermissions")[0].GetProperty("mode").GetString());

        var deny = Answer(ClaudeSession.PermissionResponseLine(r, allow: false, always: false, interrupt: true));
        Assert.Equal("deny", deny.GetProperty("behavior").GetString());
        Assert.True(deny.GetProperty("interrupt").GetBoolean());

        static JsonElement Answer(string line)
        {
            var root = JsonDocument.Parse(line).RootElement;
            Assert.Equal("control_response", root.GetProperty("type").GetString());
            var response = root.GetProperty("response");
            Assert.Equal("success", response.GetProperty("subtype").GetString());
            Assert.Equal("9a445e2d-4d07-4cdc-82e9-1cd95f0ae4b9", response.GetProperty("request_id").GetString());
            return response.GetProperty("response").Clone();
        }
    }

    private const string AskLine = """{"type":"control_request","request_id":"q1","request":{"subtype":"can_use_tool","tool_name":"AskUserQuestion","tool_use_id":"toolu_q","input":{"questions":[{"question":"Which branch name?","header":"Branch","multiSelect":false,"options":[{"label":"fix/a","description":"Short"},{"label":"fix/b"}]},{"question":"Which checks?","header":"Checks","multiSelect":true,"options":[{"label":"build"},{"label":"test"}]}]},"permission_suggestions":[]}}""";

    [Fact]
    public void QuestionsAreReadFromTheRequest()
    {
        var r = Assert.IsType<PermissionRequestEvent>(StreamJsonParser.Parse(AskLine));
        var questions = UserQuestions.From(r);
        Assert.Equal(2, questions.Count);
        Assert.Equal("Which branch name?", questions[0].Question);
        Assert.Equal("Branch", questions[0].Header);
        Assert.False(questions[0].MultiSelect);
        Assert.Equal(["fix/a", "fix/b"], questions[0].Options.Select(o => o.Label));
        Assert.Equal("Short", questions[0].Options[0].Description);
        Assert.True(questions[1].MultiSelect);

        // Another tool, or a shape it does not know, falls back to the Allow bar.
        Assert.Empty(UserQuestions.From(Assert.IsType<PermissionRequestEvent>(StreamJsonParser.Parse(Fixtures.PermissionRequest))));
        Assert.Empty(UserQuestions.From(Assert.IsType<PermissionRequestEvent>(StreamJsonParser.Parse(
            """{"type":"control_request","request_id":"q2","request":{"subtype":"can_use_tool","tool_name":"AskUserQuestion","input":{"questions":[{"question":"No options?"}]}}}"""))));
    }

    [Fact]
    public void AnswersGoBackAsTheToolInput()
    {
        var s = Feed(AskLine);
        Assert.Equal(SessionState.NeedsYou, s.State);
        s.AnswerQuestions("q1", new Dictionary<string, string> { ["Which branch name?"] = "fix/b", ["Which checks?"] = "build, test" });
        Assert.Empty(s.PendingPermissions);

        var r = Assert.IsType<PermissionRequestEvent>(StreamJsonParser.Parse(AskLine));
        var line = ClaudeSession.PermissionResponseLine(r, allow: true, always: false, interrupt: false,
            new Dictionary<string, string> { ["Which branch name?"] = "fix/b" });
        var answer = JsonDocument.Parse(line).RootElement.GetProperty("response").GetProperty("response");
        Assert.Equal("allow", answer.GetProperty("behavior").GetString());
        var input = answer.GetProperty("updatedInput");
        Assert.Equal(2, input.GetProperty("questions").GetArrayLength()); // the questions go back unchanged
        Assert.Equal("fix/b", input.GetProperty("answers").GetProperty("Which branch name?").GetString());
    }
}
