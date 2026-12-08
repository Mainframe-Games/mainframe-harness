using System.Xml;
using MainframeHarness.Core.Docs;

namespace MainframeHarness.Core.Tests.Docs;

public sealed class MarkdownToRmlTests
{
    private static string C(string md)
    {
        var rml = MarkdownToRml.Convert(md);
        AssertWellFormed(rml);
        return rml;
    }

    private static void AssertWellFormed(string rml)
    {
        var doc = new XmlDocument();
        doc.LoadXml("<root>" + rml + "</root>");
    }

    [Fact]
    public void Headings()
    {
        var r = C("# One\n## Two ##\n##### Five");
        Assert.Contains("<h1 class=\"md-h1\">One</h1>", r);
        Assert.Contains("<h2 class=\"md-h2\">Two</h2>", r);
        Assert.Contains("<h4 class=\"md-h4\">Five</h4>", r);
    }

    [Fact]
    public void ParagraphJoinsSoftBreaks() =>
        Assert.Contains("<p class=\"md-p\">a b c</p>", C("a\nb\n c\n\nnext"));

    [Fact]
    public void InlineStyles()
    {
        var r = C("**bold** and *it* and _it2_ and `co<de>` snake_case_word 2*3*4");
        Assert.Contains("<span class=\"md-bold\">bold</span>", r);
        Assert.Contains("<span class=\"md-italic\">it</span>", r);
        Assert.Contains("<span class=\"md-italic\">it2</span>", r);
        Assert.Contains("<span class=\"md-code\">co&lt;de&gt;</span>", r);
        Assert.Contains("snake_case_word", r);
    }

    [Fact]
    public void NestedEmphasis() =>
        Assert.Contains("<span class=\"md-bold\">a <span class=\"md-italic\">b</span> c</span>", C("**a *b* c**"));

    [Fact]
    public void LinksImagesAutolinks()
    {
        var r = C("[t & u](http://x.com/a?b=1&c=2) ![pic](a.png) <https://y.org> see https://z.org/p.");
        Assert.Contains("<a class=\"md-link\" href=\"http://x.com/a?b=1&amp;c=2\">t &amp; u</a>", r);
        Assert.Contains("<span class=\"md-img\">[image: pic]</span>", r);
        Assert.Contains("href=\"https://y.org\"", r);
        Assert.Contains("href=\"https://z.org/p\"", r);
    }

    [Fact]
    public void LinkWithQuoteInUrlIsEscaped() =>
        Assert.Contains("href=\"a&quot;b\"", C("[x](a\"b)"));

    [Fact]
    public void CodeFenceKeepsSpecialCharsAndIndent()
    {
        var r = C("```csharp\nif (a < b && c > d)\n    x = \"q\";\n\n```\nafter");
        Assert.Contains("md-pre md-lang-csharp", r);
        Assert.Contains("<div class=\"md-line\">if (a &lt; b &amp;&amp; c &gt; d)</div>", r);
        Assert.Contains("<div class=\"md-line\">&#160;&#160;&#160;&#160;x = &quot;q&quot;;</div>", r);
        Assert.Contains("<div class=\"md-line\">&#160;</div>", r);
        Assert.Contains("<p class=\"md-p\">after</p>", r);
    }

    [Fact]
    public void UnclosedFenceDoesNotThrow() => C("```\nstill code <\n");

    [Fact]
    public void NestedLists()
    {
        var r = C("- a\n  - b\n    - c\n- d\n\n1. one\n2. two continues\n   here");
        Assert.Contains("md-li md-depth-0\"><span class=\"md-bullet\">&#8226;</span> <span class=\"md-li-text\">a<", r);
        Assert.Contains("md-depth-1", r);
        Assert.Contains("md-depth-2", r);
        Assert.Contains("<span class=\"md-bullet\">2.</span> <span class=\"md-li-text\">two continues here<", r);
    }

    [Fact]
    public void Quote()
    {
        var r = C("> quoted *text*\n> more\n\nplain");
        Assert.Contains("<div class=\"md-quote\">", r);
        Assert.Contains("quoted <span class=\"md-italic\">text</span> more", r);
    }

    [Fact]
    public void Table()
    {
        var r = C("| A | B |\n|---|:-:|\n| 1 | `x|y` |\n| 2 |\n\ntext");
        Assert.Contains("<table class=\"md-table\">", r);
        Assert.Contains("<td class=\"md-th\">A</td>", r);
        Assert.Contains("<td><span class=\"md-code\">x|y</span></td>", r);
        Assert.Contains("<td>2</td><td></td>", r);
    }

    [Fact]
    public void RuleCommentsAndRawHtml()
    {
        var r = C("---x\n\n***\n\n<!-- gone\nmore -->\ntext <b>raw</b> <!-- inline --> end\n\n<div>block</div>");
        Assert.Contains("<hr class=\"md-hr\"/>", r);
        Assert.DoesNotContain("gone", r);
        Assert.DoesNotContain("inline", r);
        Assert.Contains("&lt;b&gt;raw&lt;/b&gt;", r);
        Assert.Contains("&lt;div&gt;block&lt;/div&gt;", r);
    }

    [Fact]
    public void FrontMatterBecomesCodeBlock()
    {
        var r = C("---\nstate: a/b.md\n---\n# T");
        Assert.Contains("md-frontmatter", r);
        Assert.Contains("state: a/b.md", r);
        Assert.Contains("<h1", r);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0\u0001 weird \ud800 chars")]
    [InlineData("[unclosed](link\n**no close\n`tick\n![x](")]
    [InlineData("| a |\n|---|\n")]
    [InlineData("- \n- ")]
    public void NeverThrowsAndStaysWellFormed(string md) => C(md);

    // RmlUi rejects a whole SetRml string with a stray {{ or }}: braces must never reach it raw (issue #4).
    [Theory]
    [InlineData("C# `$\"stash@{{{i}}}\"` and {\"a\":{\"b\":1}}")]
    [InlineData("```\nvar s = $\"{{x}}\";\n```")]
    public void BracesAreEscaped(string md)
    {
        var r = C(md);
        Assert.DoesNotContain("{", r);
        Assert.DoesNotContain("}", r);
        Assert.Contains("&#123;", r);
    }

    [Fact]
    public void RealAgentsMdIsWellFormed()
    {
        const string path = "/Users/brogan/mainframe/mainframe-engine/AGENTS.md";
        if (!File.Exists(path))
            Assert.Skip("engine checkout not present");
        var r = C(File.ReadAllText(path));
        Assert.Contains("Mainframe Engine", r);
        Assert.Contains("md-table", C("| a | b |\n|-|-|\n| 1 | 2 |"));
    }
}
