using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Tests.Claude;

namespace MainframeHarness.Core.Tests;

// Render on demand: a Claude event from the reader thread wakes the app's loop, which draws it.
public class UiWakeTests
{
    [Fact]
    public void AClaudeEventWakesTheUi()
    {
        var wakes = 0;
        UiWake.Handler = () => Interlocked.Increment(ref wakes);
        try
        {
            var s = new ClaudeSession(new ClaudeSessionOptions { WorkingDirectory = "/tmp/x" });
            s.HandleLine(Fixtures.ResultOk);
            Assert.True(Volatile.Read(ref wakes) >= 1); // other tests' sessions may wake it too
        }
        finally
        {
            UiWake.Handler = null;
        }
    }
}
