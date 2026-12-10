using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

public class AuthErrorTests
{
    private const string Expired = "Failed to authenticate: OAuth session expired and could not be refreshed";

    private static TranscriptItem Item(TranscriptKind kind, string text = "") => new() { Kind = kind, Text = text };

    [Fact]
    public void OnlyAnExpiredLoginIsAnAuthError()
    {
        Assert.True(AuthError.Is(Expired));
        Assert.False(AuthError.Is("boom"));
        Assert.False(AuthError.Is("No conversation found with session ID: gone"));
    }

    [Fact]
    public void LoginIsOfferedUntilALaterTurnEnds()
    {
        List<TranscriptItem> items = [Item(TranscriptKind.Result), Item(TranscriptKind.Error, Expired)];
        Assert.True(AuthError.NeedsLogin(items, 1));
        Assert.False(AuthError.NeedsLogin(items, 0));

        items.AddRange([Item(TranscriptKind.User, "again"), Item(TranscriptKind.Assistant, "hi"), Item(TranscriptKind.Result)]);
        Assert.False(AuthError.NeedsLogin(items, 1));
    }

    [Fact]
    public void OtherErrorsGetNoLogin()
    {
        Assert.False(AuthError.NeedsLogin([Item(TranscriptKind.Error, "boom")], 0));
    }
}
