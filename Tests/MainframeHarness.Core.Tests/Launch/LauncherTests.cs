using MainframeHarness.Core.Launch;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Tests.Launch;

public sealed class LauncherTests
{
    private sealed class Fake : ProcessRunner
    {
        public List<(string File, string[] Args)> Calls { get; } = [];

        public override Task<ProcessResult> RunAsync(string file, IEnumerable<string> args, string workingDirectory,
            string? stdin = null, CancellationToken cancellationToken = default)
        {
            Calls.Add((file, args.ToArray()));
            return Task.FromResult(new ProcessResult(0, "", "", file));
        }
    }

    private static void Is((string File, string[] Args) call, string file, params string[] args)
    {
        Assert.Equal(file, call.File);
        Assert.Equal(args, call.Args);
    }

    [Fact]
    public async Task MacCommands()
    {
        var f = new Fake();
        var l = new Launcher(f, LaunchOs.MacOs);
        await l.OpenInVsCodeAsync("/tmp");
        await l.OpenTerminalAsync("/tmp");
        await l.RevealInFinderAsync("/tmp");
        await l.OpenFileAsync("/tmp/a.md");
        await l.OpenUrlAsync("https://example.com/x");
        Is(f.Calls[0], "code", "/tmp");
        Is(f.Calls[1], "open", "-a", "Terminal", "/tmp");
        Is(f.Calls[2], "open", "/tmp");
        Is(f.Calls[3], "open", "/tmp/a.md");
        Is(f.Calls[4], "open", "https://example.com/x");
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://x.com")]
    [InlineData("not a url")]
    public async Task NonHttpUrlIsRejectedWithoutRunning(string url)
    {
        var f = new Fake();
        var r = await new Launcher(f, LaunchOs.MacOs).OpenUrlAsync(url);
        Assert.False(r.Success);
        Assert.Empty(f.Calls);
    }

    [Fact]
    public async Task OtherOsesUseTheirOpeners()
    {
        var f = new Fake();
        await new Launcher(f, LaunchOs.Linux).OpenFileAsync("/tmp/a");
        await new Launcher(f, LaunchOs.Windows).OpenFileAsync("C:\\a");
        Assert.Equal("xdg-open", f.Calls[0].File);
        Is(f.Calls[1], "cmd", "/c", "start", "", "C:\\a");
    }
}
