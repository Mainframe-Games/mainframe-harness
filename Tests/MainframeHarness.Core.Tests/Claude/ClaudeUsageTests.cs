using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

public class ClaudeUsageTests
{
    private const string Body = """
        {"five_hour":{"utilization":0.4231,"resets_at":"2026-12-09T23:00:00Z"},
         "seven_day":{"utilization":0.07,"resets_at":1765843200},
         "seven_day_opus":{"utilization":null,"resets_at":null}}
        """;

    [Fact]
    public void ReadsBothWindows()
    {
        var usage = ClaudeUsage.Parse(Body);
        Assert.NotNull(usage);
        Assert.Equal(42, usage.FiveHour?.Percent);
        Assert.Equal(DateTimeOffset.Parse("2026-12-09T23:00:00Z", null), usage.FiveHour?.ResetsAt);
        Assert.Equal(7, usage.SevenDay?.Percent);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1765843200), usage.SevenDay?.ResetsAt);
        // A window the API reports as unused yet has no number to show.
        Assert.Null(usage.SevenDayOpus);
    }

    [Theory]
    [InlineData("""{"five_hour":{"utilization":1}}""", 100)]
    [InlineData("""{"five_hour":{"utilization":86}}""", 86)]
    public void TakesAFractionOrAWholePercent(string json, int expected) =>
        Assert.Equal(expected, ClaudeUsage.Parse(json)?.FiveHour?.Percent);

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"five_hour":null,"seven_day":null}""")]
    public void NoWindowsIsNoUsage(string json) => Assert.Null(ClaudeUsage.Parse(json));

    [Fact]
    public void ReadsTheStoredOauthToken()
    {
        Assert.Equal("oat-1", ClaudeUsage.AccessToken("""{"claudeAiOauth":{"accessToken":"oat-1","expiresAt":1}}"""));
        Assert.Null(ClaudeUsage.AccessToken("""{"claudeAiOauth":{}}"""));
        Assert.Null(ClaudeUsage.AccessToken("nonsense"));
    }
}
