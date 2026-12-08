using MainframeHarness.Core.Just;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Tests.Just;

public sealed class JustRunnerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("harness-just").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private sealed class Fake(Func<string[], ProcessResult> reply) : ProcessRunner
    {
        public List<string[]> Calls { get; } = [];

        public override Task<ProcessResult> RunAsync(string file, IEnumerable<string> args, string workingDirectory,
            string? stdin = null, CancellationToken cancellationToken = default)
        {
            var a = args.ToArray();
            Calls.Add(a);
            return Task.FromResult(reply(a));
        }
    }

    [Fact]
    public void ParsesJsonSkippingPrivate()
    {
        var recipes = JustRunner.ParseJson(JustFixtures.Dump)!;
        Assert.Equal(["bench", "build", "golden-update", "nodoc"], recipes.Select(r => r.Name).Order());
        var build = recipes.Single(r => r.Name == "build");
        Assert.StartsWith("Build the solution", build.Doc);
        Assert.Equal(["config"], build.Parameters);
        Assert.Null(recipes.Single(r => r.Name == "nodoc").Doc);
        Assert.Equal(["a", "b"], recipes.Single(r => r.Name == "nodoc").Parameters);
        Assert.Null(JustRunner.ParseJson("garbage"));
    }

    [Fact]
    public async Task ListUsesJsonThenFallsBackToSummary()
    {
        File.WriteAllText(Path.Combine(_root, "justfile"), "");
        var json = new Fake(_ => new ProcessResult(0, JustFixtures.Dump, "", "just"));
        Assert.Equal(4, (await new JustRunner(json).ListAsync(_root, TestContext.Current.CancellationToken)).Count);
        Assert.Equal(["--dump", "--dump-format", "json"], json.Calls[0]);

        var old = new Fake(a => a[0] == "--summary" ? new ProcessResult(0, "build test _x\n", "", "just") : new ProcessResult(1, "", "bad", "just"));
        Assert.Equal(["build", "test"], (await new JustRunner(old).ListAsync(_root, TestContext.Current.CancellationToken)).Select(r => r.Name));

        var missing = new Fake(_ => new ProcessResult(-1, "", "no just", "just"));
        Assert.Empty(await new JustRunner(missing).ListAsync(_root, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NoJustfileMeansNoProcess()
    {
        var fake = new Fake(_ => new ProcessResult(0, "", "", ""));
        Assert.Empty(await new JustRunner(fake).ListAsync(_root, TestContext.Current.CancellationToken));
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task RunPassesRecipeAndArgs()
    {
        var fake = new Fake(_ => new ProcessResult(0, "", "", ""));
        await new JustRunner(fake).RunAsync(_root, "build", ["Release"], TestContext.Current.CancellationToken);
        Assert.Equal(["build", "Release"], fake.Calls[0]);
    }

    [Fact]
    public async Task RunningCommandStreamsLinesAndExit()
    {
        var cmd = RunningCommand.Start("sh", ["-c", "echo out; echo err 1>&2; exit 3"], _root);
        for (var i = 0; i < 200 && !cmd.HasExited; i++) await Task.Delay(25, TestContext.Current.CancellationToken);
        var lines = new List<string>();
        Assert.True(cmd.HasExited);
        Assert.Equal(2, cmd.DrainLines(lines));
        Assert.Contains("out", lines);
        Assert.Contains("err", lines);
        Assert.Equal(3, cmd.ExitCode);
        cmd.Kill();

        var bad = RunningCommand.Start("/nonexistent/tool-xyz", [], _root);
        Assert.True(bad.HasExited);
        Assert.Equal(-1, bad.ExitCode);
    }
}
