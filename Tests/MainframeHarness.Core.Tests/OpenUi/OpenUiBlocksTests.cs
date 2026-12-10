using MainframeHarness.Core.Docs;
using MainframeHarness.Core.OpenUi;

namespace MainframeHarness.Core.Tests.OpenUi;

public sealed class OpenUiBlocksTests
{
    [Fact]
    public void SplitsMixedReply()
    {
        var runs = OpenUiBlocks.Split("Here is the status:\n```openui\nroot = Stack([Text(\"a\")])\n```\nAnything else?");
        Assert.Equal(3, runs.Count);
        Assert.Equal(new OpenUiBlocks.Run(false, "Here is the status:"), runs[0]);
        Assert.Equal(new OpenUiBlocks.Run(true, "root = Stack([Text(\"a\")])"), runs[1]);
        Assert.Equal(new OpenUiBlocks.Run(false, "Anything else?"), runs[2]);
    }

    [Fact]
    public void UnterminatedFenceRunsToEnd()
    {
        var runs = OpenUiBlocks.Split("Intro\n```openui\nroot = Stack([\n  Text(\"a\")");
        Assert.Equal(2, runs.Count);
        Assert.True(runs[1].IsOpenUi);
        Assert.Equal("root = Stack([\n  Text(\"a\")", runs[1].Text);
    }

    [Fact]
    public void OtherFencesStayMarkdown()
    {
        var text = "```bash\njust test\n```\n```openui-js\nx()\n```";
        var runs = OpenUiBlocks.Split(text);
        Assert.Single(runs);
        Assert.False(runs[0].IsOpenUi);
    }

    [Fact]
    public void CodeOnTheOpeningLine()
    {
        var runs = OpenUiBlocks.Split("```openui root = Stack([])\n```");
        Assert.Equal(new OpenUiBlocks.Run(true, "root = Stack([])"), Assert.Single(runs));
    }

    [Fact]
    public void OffRendersCode()
    {
        // With generative UI off the reply goes through markdown whole: the block is an ordinary code block.
        var rml = MarkdownToRml.Convert("Status:\n```openui\nroot = Stack([Text(\"a\")])\n```");
        Assert.Contains("md-pre md-lang-openui", rml, StringComparison.Ordinal);
        Assert.DoesNotContain("oui-stack", rml, StringComparison.Ordinal);
    }
}
