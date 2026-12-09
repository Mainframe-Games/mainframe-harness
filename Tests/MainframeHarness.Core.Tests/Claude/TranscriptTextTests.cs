using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

public class TranscriptTextTests
{
    [Fact]
    public void NamesTheSpeakerAndKeepsTheText()
    {
        var text = TranscriptText.Plain([
            new TranscriptItem { Kind = TranscriptKind.User, Text = "run the tests" },
            new TranscriptItem { Kind = TranscriptKind.Tool, ToolName = "Bash", ToolSummary = "Bash  just test" },
            new TranscriptItem { Kind = TranscriptKind.Assistant, Text = "198 pass.\n" },
        ]);

        Assert.Equal("You\nrun the tests\n\n· Bash  just test\n\nClaude\n198 pass.\n", text);
    }

    [Fact]
    public void PlansBecomeCheckBoxes()
    {
        var text = TranscriptText.Plain([
            new TranscriptItem
            {
                Kind = TranscriptKind.Plan,
                PlanItems = [new PlanItem("first", "completed"), new PlanItem("second", "in_progress")],
            },
        ]);

        Assert.Equal("Plan\n- [x] first\n- [ ] second\n", text);
    }

    [Fact]
    public void ResultLinesHaveNoSpeaker() =>
        Assert.Equal("2 tools · 14s\n", TranscriptText.Plain([new TranscriptItem { Kind = TranscriptKind.Result, Text = "2 tools · 14s" }]));

    [Fact]
    public void NothingToCopyIsEmpty() => Assert.Equal("", TranscriptText.Plain([]));
}
