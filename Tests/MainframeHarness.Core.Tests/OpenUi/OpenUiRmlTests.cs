using System.Text.RegularExpressions;
using System.Xml;
using MainframeHarness.Core.OpenUi;
using MainframeHarness.Core.Settings;

namespace MainframeHarness.Core.Tests.OpenUi;

public sealed partial class OpenUiRmlTests
{
    private static readonly string[] V1Components =
        ["Stack", "Row", "Card", "Separator", "Header", "Text", "Code", "Callout", "Tag", "Table", "List", "Progress",
         "Button", "TextInput", "Select", "Checkbox"];

    private static OpenUiRml.Rendered R(string source, bool stale = false)
    {
        var r = OpenUiRml.RenderBlock(source, "7:0", stale);
        var doc = new XmlDocument();
        doc.LoadXml("<root>" + r.Rml + "</root>"); // well-formed, or RmlUi rejects the whole fragment
        return r;
    }

    [Fact]
    public void HarnessLibraryHoldsTheV1Components()
    {
        var lib = OuiLibrary.Harness;
        Assert.Equal(V1Components.Order(), lib.Components.Keys.Order());
        Assert.Equal("Stack", lib.Root);
        Assert.Equal(V1Components.Order(), lib.Examples.Keys.Order());
    }

    [Fact]
    public void SignaturesFollowTheSchemaOrder()
    {
        // The prompt shows the signatures and the schema maps arguments: they must name the same props in order.
        foreach (var c in OuiLibrary.Harness.Components.Values)
        {
            var parameters = SignatureParam().Matches(c.Signature).Select(m => (m.Groups[1].Value, Required: m.Groups[2].Length == 0)).ToList();
            Assert.True(c.Props.Select(p => (p.Name, p.Required)).SequenceEqual(parameters), $"{c.Name}: {c.Signature}");
        }
    }

    [Theory]
    [InlineData("Stack", "oui-stack oui-gap-small")]
    [InlineData("Row", "oui-row oui-align-end")]
    [InlineData("Card", "oui-card-title\">Build<")]
    [InlineData("Separator", "md-hr")]
    [InlineData("Header", "oui-subtitle\">3 waiting for review<")]
    [InlineData("Text", "<span class=\"md-bold\">ClaudeSession.cs</span>")]
    [InlineData("Code", "md-pre md-lang-bash")]
    [InlineData("Callout", "oui-callout oui-error")]
    [InlineData("Tag", "oui-tag oui-tag-amber\">2 flaky<")]
    [InlineData("Table", "<td class=\"md-th\">Result</td>")]
    [InlineData("List", "<span class=\"md-bullet\">3.</span>")]
    [InlineData("Progress", "style=\"width: 60%;\"")]
    [InlineData("Button", "class=\"btn oui-btn primary\" data-action=\"oui\" data-arg=\"7:0:0\">Ship it<")]
    [InlineData("TextInput", "placeholder=\"Branch name\"")]
    [InlineData("Select", "<option value=\"sonnet\" selected=\"selected\">sonnet</option>")]
    [InlineData("Checkbox", "checked=\"checked\"")]
    public void Component(string name, string expected)
    {
        var r = R(OuiLibrary.Harness.Examples[name]);
        Assert.Empty(r.Result.Errors);
        Assert.Contains(expected, r.Rml, StringComparison.Ordinal);
    }

    [Fact]
    public void EscapesText()
    {
        var r = R("""
            root = Stack([Header("<script>&"), Text("a <b> & {{x}}"), Table(["<h>"], [["<c>&"]])])
            """);
        Assert.DoesNotContain("<script>", r.Rml, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", r.Rml, StringComparison.Ordinal);
        Assert.DoesNotContain("{{", r.Rml, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;&amp;", r.Rml, StringComparison.Ordinal);
        Assert.Contains("&lt;c&gt;&amp;", r.Rml, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownComponentIsChip()
    {
        var r = R("""root = Stack([Foo("x"), Text("ok")])""");
        Assert.Contains("unknown: Foo", r.Rml, StringComparison.Ordinal);
        Assert.Contains(">ok<", r.Rml, StringComparison.Ordinal);
    }

    [Fact]
    public void QueryIsUnsupported()
    {
        var inline = R("""root = Stack([Text("a"), Query("tickets", {}, {})])""");
        Assert.Contains("Query is not supported here.", inline.Rml, StringComparison.Ordinal);
        Assert.Contains(">a<", inline.Rml, StringComparison.Ordinal);

        var statement = R("""
            t = Query("tickets", {}, {rows: [1, 2]})
            root = Stack([Text("n: " + @Count(t.rows))])
            """);
        Assert.Contains("Data queries are not supported here", statement.Rml, StringComparison.Ordinal);
        Assert.Contains("n: 2", statement.Rml, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("root = \"hello\"", "no-root")]
    [InlineData("this is not a program", "parse-failed")]
    public void ParseErrorShowsSource(string source, string code)
    {
        var r = R(source);
        Assert.Contains("md-pre md-lang-openui", r.Rml, StringComparison.Ordinal);
        Assert.Contains($"oui-fail\">OpenUI {code}:", r.Rml, StringComparison.Ordinal);
        Assert.Contains(source.Split(' ')[0], r.Rml, StringComparison.Ordinal);
    }

    [Fact]
    public void StaleBlockIsDisabled()
    {
        var r = R(OuiLibrary.Harness.Examples["TextInput"], stale: true);
        Assert.DoesNotContain("data-action", r.Rml, StringComparison.Ordinal);
        Assert.Contains("<span class=\"btn oui-btn disabled\">Create</span>", r.Rml, StringComparison.Ordinal);
        Assert.Contains("disabled=\"disabled\"", r.Rml, StringComparison.Ordinal);
        Assert.Contains("oui oui-stale", r.Rml, StringComparison.Ordinal);
    }

    [Fact]
    public void BoundInputShowsTheState()
    {
        var state = new OuiObject { ["$branch"] = "fix/parser" };
        var r = OpenUiRml.RenderBlock(OuiLibrary.Harness.Examples["TextInput"], "1:0", false, state);
        Assert.Contains("value=\"fix/parser\"", r.Rml, StringComparison.Ordinal);
        Assert.Equal(["TextInput", "Button"], r.Nodes.Select(n => n.Type));
    }

    [Fact]
    public void StylesUseThemedColoursOrStatusHues()
    {
        // A colour outside the theme keys would stay the same in every theme; the status hues are meant to.
        string[] status = ["#f59e0b", "#22c55e", "#f87171", "#ef4444"];
        var css = File.ReadAllLines(Path.Combine(RepoRoot(), "Src", "MainframeHarness", "Assets", "Harness", "harness.rcss"))
            .Where(l => l.StartsWith(".oui", StringComparison.Ordinal));
        var colours = css.SelectMany(l => Hex().Matches(l).Select(m => m.Value.ToLowerInvariant())).Distinct().ToList();
        Assert.NotEmpty(colours);
        Assert.All(colours, c => Assert.True(Themes.ThemedColors.Contains(c) || status.Contains(c), c));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MainframeHarness.slnx")))
            dir = dir.Parent;
        return dir!.FullName;
    }

    [GeneratedRegex(@"(\w+)(\??):")]
    private static partial Regex SignatureParam();

    [GeneratedRegex(@"#[0-9a-fA-F]{6}\b")]
    private static partial Regex Hex();
}
