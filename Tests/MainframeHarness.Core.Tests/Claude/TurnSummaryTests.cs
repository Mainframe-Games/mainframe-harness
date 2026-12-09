using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

public class TurnSummaryTests
{
    [Theory]
    [InlineData(3300, "3.3s")]
    [InlineData(59900, "59.9s")]
    [InlineData(60000, "1m 00s")]
    [InlineData(154000, "2m 34s")]
    [InlineData(610800, "10m 10s")]
    [InlineData(3599000, "59m 59s")]
    [InlineData(3600000, "1h 00m 00s")]
    [InlineData(7354000, "2h 02m 34s")]
    public void Duration(long ms, string expected) => Assert.Equal(expected, TurnSummary.Duration(ms));

    [Theory]
    [InlineData(900, "0s")]
    [InlineData(12400, "12s")]
    [InlineData(59999, "59s")]
    [InlineData(154000, "2m 34s")]
    public void ElapsedTicksInWholeSeconds(long ms, string expected) => Assert.Equal(expected, TurnSummary.Elapsed(ms));

    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(1000, "1.0k")]
    [InlineData(29096, "29.1k")]
    [InlineData(1250000, "1.3M")]
    public void Tokens(long n, string expected) => Assert.Equal(expected, TurnSummary.Tokens(n));

    [Fact]
    public void TheResultLineCarriesTimeTokensAndCost()
    {
        var s = new ClaudeSession(new ClaudeSessionOptions());
        s.HandleLine(Fixtures.ResultUsageLine);
        s.DrainChanges();
        var line = s.Items.Single(i => i.Kind == TranscriptKind.Result).Text;
        Assert.Equal("2.6s · 120.0k in · 900 out · $0.0332", line);
    }
}
