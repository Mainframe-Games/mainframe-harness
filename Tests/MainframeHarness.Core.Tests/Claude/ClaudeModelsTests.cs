using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

public sealed class ClaudeModelsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mfh-models").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData("claude-opus-5-5", "Opus 5.5")]
    [InlineData("claude-haiku-4-5-20251001", "Haiku 4.5")]
    [InlineData("claude-fable-5-2[1m]", "Fable 5.2 (1M)")]
    [InlineData("fable[1m]", "Fable (1M)")]
    [InlineData("sonnet", "Sonnet")]
    public void DisplayNames(string id, string expected) => Assert.Equal(expected, ClaudeModels.DisplayName(id));

    [Fact]
    public void ReadsTheConfiguredDefaultAndResolvesAliasesFromStoredSessions()
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), """{ "model": "fable[1m]" }""");
        var projects = Directory.CreateDirectory(Path.Combine(_dir, "projects", "-p")).FullName;
        File.WriteAllText(Path.Combine(projects, "a.jsonl"),
            """{"message":{"model":"claude-fable-5-2"}}""" + "\n" + """{"message":{"model":"claude-haiku-4-5"}}""" + "\n");
        if (Environment.GetEnvironmentVariable("ANTHROPIC_MODEL") is null)
            Assert.Equal("fable[1m]", ClaudeModels.ConfiguredDefault(_dir));
        Assert.Equal("claude-haiku-4-5", ClaudeModels.LastUsed(Path.Combine(_dir, "projects")));
        Assert.Equal("claude-fable-5-2[1m]", ClaudeModels.Resolve("fable[1m]", Path.Combine(_dir, "projects")));
        Assert.Equal("opus", ClaudeModels.Resolve("opus", Path.Combine(_dir, "projects")));
    }
}
