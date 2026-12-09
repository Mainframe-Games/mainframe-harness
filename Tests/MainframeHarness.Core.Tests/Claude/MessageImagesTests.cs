using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

public class MessageImagesTests
{
    [Fact]
    public void AttachedPathsOnTheirOwnLines()
    {
        var text = "have more context about what is happening\n/tmp/a-20261209.png\n\"/tmp/b 2.jpg\"\n/tmp/a-20261209.png";
        Assert.Equal(["/tmp/a-20261209.png", "/tmp/b 2.jpg"], MessageImages.From(text));
    }

    [Theory]
    [InlineData("See /tmp/a.png for details.")]          // mid-sentence, not an attachment
    [InlineData("/tmp/notes.txt")]                        // not an image
    [InlineData("docs/images/session.png")]               // relative, not how attachments are written
    [InlineData("")]
    public void NothingToDraw(string text) => Assert.Empty(MessageImages.From(text));
}
