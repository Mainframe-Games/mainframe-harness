using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

public class SelectableRmlTests
{
    [Fact]
    public void EachWordBecomesANumberedSpan()
    {
        List<string> words = [];
        var rml = SelectableRml.Wrap("two words", words);

        // The space rides inside the first span: RmlUi drops whitespace standing alone between two elements.
        Assert.Equal("<span class=\"w\" data-w=\"0\">two </span><span class=\"w\" data-w=\"1\">words</span>", rml);
        Assert.Equal(["two ", "words"], words);
        Assert.Equal("two words", string.Concat(words));
    }

    [Fact]
    public void TagsAndSpacingAreLeftAlone()
    {
        List<string> words = [];
        var rml = SelectableRml.Wrap("<p class=\"md-p\">a <b>bold</b>\nline</p>", words);

        Assert.StartsWith("<p class=\"md-p\">", rml, StringComparison.Ordinal);
        Assert.Contains("<b><span class=\"w\" data-w=\"1\">bold</span></b>", rml, StringComparison.Ordinal);
        Assert.Contains("</b><span class=\"w\" data-w=\"2\">\nline</span>", rml, StringComparison.Ordinal);
        Assert.Equal(["a ", "bold", "\nline"], words);
    }

    [Fact]
    public void SpacesNextToInlineElementsAreKept()
    {
        // RmlUi drops a text node of only whitespace, and Claude's replies are full of "**plus** SVG", "`$state` binding".
        List<string> words = [];
        var rml = SelectableRml.Wrap("divs <b>plus</b> SVG, no <code>$state</code> binding: <b>a</b> <code>b</code>\n<p>x</p>", words);

        Assert.Contains("</b><span class=\"w\" data-w=\"2\"> SVG, </span>", rml, StringComparison.Ordinal);
        Assert.Contains("</code><span class=\"w\" data-w=\"5\"> binding: </span>", rml, StringComparison.Ordinal);
        Assert.Contains("</b><span class=\"w\" data-w=\"7\">&#160;</span><code>", rml, StringComparison.Ordinal);
        Assert.Contains("</code>\n<p>", rml, StringComparison.Ordinal); // a line break between blocks stays bare
        Assert.Equal("divs plus SVG, no $state binding: a bx", string.Concat(words));
    }

    [Fact]
    public void NumberingContinuesAcrossMessages()
    {
        List<string> words = [];
        SelectableRml.Wrap("first", words);
        var second = SelectableRml.Wrap("second", words);

        Assert.Contains("data-w=\"1\"", second, StringComparison.Ordinal);
        Assert.Equal(["first", "second"], words);
    }

    [Fact]
    public void TheClipboardWordIsTheUnescapedOne()
    {
        List<string> words = [];
        SelectableRml.Wrap("a&amp;b &lt;tag&gt; &#123;x&#125; plain", words);

        Assert.Equal(["a&b ", "<tag> ", "{x} ", "plain"], words);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<img src=\"icons/x.svg\"/>")]
    public void NothingToWrapAddsNoWords(string rml)
    {
        List<string> words = [];
        Assert.Equal(rml, SelectableRml.Wrap(rml, words));
        Assert.Empty(words);
    }

    [Fact]
    public void AnUnclosedTagIsCopiedAsItIs()
    {
        List<string> words = [];
        Assert.EndsWith("<b", SelectableRml.Wrap("text <b", words), StringComparison.Ordinal);
        Assert.Equal(["text "], words);
    }
}
