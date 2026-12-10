using MainframeHarness.Core.OpenUi;

namespace MainframeHarness.Core.Tests.OpenUi;

public sealed class OpenUiPromptTests
{
    private static readonly string Prompt = OpenUiPrompt.Build(OuiLibrary.Harness);

    [Fact]
    public void NamesEveryComponent()
    {
        // Each signature lists the parameters in the schema's order (OpenUiRmlTests.SignaturesFollowTheSchemaOrder).
        foreach (var c in OuiLibrary.Harness.Components.Values)
        {
            Assert.Contains("`" + c.Signature + "`", Prompt, StringComparison.Ordinal);
            Assert.Contains(OuiLibrary.Harness.Examples[c.Name].Split('\n')[^1], Prompt, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryBlockInThePromptRendersCleanly()
    {
        // The prompt teaches by example: an example with an error would teach the error.
        var blocks = OpenUiBlocks.Split(Prompt.Replace("\n  ", "\n", StringComparison.Ordinal)).Where(r => r.IsOpenUi).ToList();
        Assert.Equal(OuiLibrary.Harness.Components.Count + 1, blocks.Count);
        Assert.All(blocks, b => Assert.Empty(OpenUiRml.RenderBlock(b.Text, "0:0", stale: false).Result.Errors));
    }

    [Fact]
    public void ASuggestedNextMoveIsAButtonThatSendsItsPrompt()
    {
        const string button = """Button("Merge it and clean up", @ToAssistant("Merge it and clean up"), "primary")""";
        Assert.Contains(button, Prompt.ReplaceLineEndings(" "), StringComparison.Ordinal);
        Assert.Empty(OpenUiRml.RenderBlock("root = " + button, "0:0", stale: false).Result.Errors);
    }
}
