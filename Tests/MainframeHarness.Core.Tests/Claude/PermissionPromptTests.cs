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
}
