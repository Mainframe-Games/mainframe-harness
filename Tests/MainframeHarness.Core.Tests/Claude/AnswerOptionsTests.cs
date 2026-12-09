using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

public class AnswerOptionsTests
{
    [Fact]
    public void BoldLabelledChoices()
    {
        var text = """
            The one thing I need from you: where do commit and staging go?

            - **A (my pick):** move the staged list into the Git view.
            - **B (cheap):** keep Git as a fourth tab.

            Which way do you want to go?
            """;
        Assert.Equal(["A", "B"], AnswerOptions.From(text));
    }

    [Fact]
    public void NumberedChoicesKeepTheirWholeLabel()
    {
        var text = """
            Three choices:

            1. **Merge #6 first, then branch fresh off main** — my pick, it is reviewed and green.
            2. **Stack on `session-tab`** — the review goes stale.
            3. **Branch off main anyway** — it would conflict.

            Which should we use?
            """;
        Assert.Equal(["Merge #6 first, then branch fresh off main", "Stack on session-tab", "Branch off main anyway"],
            AnswerOptions.From(text));
    }

    [Fact]
    public void AClosedQuestionOffersYesAndNo() =>
        Assert.Equal(["Yes", "No"], AnswerOptions.From("I can delete the old panel too.\n\nShould I go ahead?"));

    [Fact]
    public void AnOpenQuestionOffersNothing() =>
        Assert.Empty(AnswerOptions.From("What do you want someone to do when they land on it?"));

    [Fact]
    public void ProseThatMerelyUsesBoldIsNotAMenu() =>
        Assert.Empty(AnswerOptions.From("**What you get.** A new tab.\n\n**The risk.** None.\n\nWhat shall we build next?"));

    [Fact]
    public void ASummaryThatHappensToBeBulletedIsNotAMenu()
    {
        // The commonest message Claude Code writes: a list of what changed, then "shall I commit?". Offering the
        // section headings as answers would send one of them as a fresh instruction on a single click.
        var text = """
            - **Core** a new parser.
            - **UI** a new bar.

            Shall I commit it?
            """;
        Assert.Equal(["Yes", "No"], AnswerOptions.From(text));
    }

    [Fact]
    public void AFencedBlockIsNotAMenu()
    {
        var text = "Here is the markdown:\n\n```markdown\n- **Alpha** one\n- **Beta** two\n```\n\nWhich one do you want?";
        Assert.Empty(AnswerOptions.From(text));
    }

    [Fact]
    public void AnAlternativeQuestionIsNotYesOrNo() =>
        Assert.Empty(AnswerOptions.From("Should I commit this or wait for review?"));

    [Fact]
    public void BoldItalicLabelsKeepNoStrayAsterisk() =>
        Assert.Equal(["A", "B"], AnswerOptions.From("- ***A*** one\n- ***B*** two\n\nWhich do you want?"));

    [Theory]
    [InlineData("Done. The tests pass.")]
    [InlineData("")]
    [InlineData("   ")]
    public void NotAQuestion(string text) => Assert.Empty(AnswerOptions.From(text));
}
