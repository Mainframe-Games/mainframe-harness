using MainframeHarness.Core.OpenUi;

namespace MainframeHarness.Core.Tests.OpenUi;

/// <summary>What the conformance fixtures leave out: @Each (spec §3.5 has no fixtures), the ECMA-262 coercions'
/// edges, and a valid render after every streamed chunk.</summary>
public sealed class OpenUiEvaluatorTests
{
    private static OuiResult Run(string text) => OuiEvaluator.Evaluate(OuiProgram.Parse(text), OpenUiConformanceTests.Library());

    private static List<object?> Children(OuiResult r) => (List<object?>)r.Root!.Props["children"]!;

    [Fact]
    public void EachBindsTheElementAndShadows()
    {
        var r = Run("""
            root = Stack(@Each(items, "t", Text(t.name)))
            items = [{name: "a"}, {name: "b"}]
            t = Text("statement t")
            """);
        Assert.Equal(["a", "b"], Children(r).Cast<OuiComponent>().Select(c => c.Props["text"]));
        Assert.Contains("t", r.Orphans);
    }

    [Fact]
    public void EachNestedSameNameShadowsOuter()
    {
        var r = Run("""
            root = Stack(@Each([[1, 2], [3]], "x", Card("row", @Each(x, "x", Text("" + x)))))
            """);
        var cards = Children(r).Cast<OuiComponent>().ToList();
        Assert.Equal(2, cards.Count);
        Assert.Equal(["1", "2"], ((List<object?>)cards[0].Props["children"]!).Cast<OuiComponent>().Select(c => c.Props["text"]));
    }

    [Fact]
    public void EachOnNonArrayIsEmpty() =>
        Assert.Empty(Children(Run("root = Stack(@Each(\"x\", \"t\", Text(t)))")));

    [Fact]
    public void EachActionCapturesItsElement()
    {
        var r = Run("""
            root = Stack(@Each([{id: "a"}, {id: "b"}], "t", Button("Pick", @Set($sel, t.id))))
            """);
        var steps = Children(r).Cast<OuiComponent>().Select(b => ((OuiAction)b.Props["action"]!).Steps[0]).ToList();
        Assert.Equal(["$sel", "a"], steps[0].Args);
        Assert.Equal(["$sel", "b"], steps[1].Args);
        Assert.Equal("b", steps[1].Scope!["t"] is OuiObject o ? o["id"] : null);
    }

    [Theory]
    [InlineData(1e21, "1e+21")]
    [InlineData(123456789012345680000.0, "123456789012345680000")]
    [InlineData(0.000001, "0.000001")]
    [InlineData(1e-7, "1e-7")]
    [InlineData(0.30000000000000004, "0.30000000000000004")]
    [InlineData(-0.0, "0")]
    [InlineData(-1.5, "-1.5")]
    [InlineData(100.0, "100")]
    [InlineData(1.2345e-10, "1.2345e-10")]
    public void NumberToStringFollowsEcma(double value, string expected) =>
        Assert.Equal(expected, OuiJs.NumberToString(value));

    [Theory]
    [InlineData(" 12 ", 12)]
    [InlineData("0x1F", 31)]
    [InlineData("0b101", 5)]
    [InlineData("1e3", 1000)]
    [InlineData(".5", 0.5)]
    [InlineData("5.", 5)]
    [InlineData("", 0)]
    [InlineData("-Infinity", double.NegativeInfinity)]
    public void StringToNumberFollowsEcma(string s, double expected) =>
        Assert.Equal(expected, OuiJs.StringToNumber(s));

    [Theory]
    [InlineData("abc")]
    [InlineData("1e")]
    [InlineData("1 2")]
    [InlineData("0x")]
    public void NonNumericStringsAreNaN(string s) => Assert.True(double.IsNaN(OuiJs.StringToNumber(s)));

    [Fact]
    public void LooseEqualityEdges()
    {
        Assert.False(OuiJs.LooseEquals("abc", 0.0)); // NaN, not the spec's arithmetic 0
        Assert.True(OuiJs.LooseEquals(new List<object?> { 1.0, 2.0 }, "1,2"));
        Assert.True(OuiJs.LooseEquals(true, "1"));
        Assert.False(OuiJs.LooseEquals(null, false));
        Assert.False(OuiJs.LooseEquals(new OuiObject(), new OuiObject()));
    }

    [Fact]
    public void RoundIsMathRoundAndMapsLists()
    {
        var r = Run("""root = Stack([Table([Col("r", [@Round(2.5), @Round(-1.5), @Round(1.005, 2), @Round([1.4, [2.6]])])])])""");
        var col = (OuiComponent)((List<object?>)((OuiComponent)Children(r)[0]!).Props["columns"]!)[0]!;
        var data = (List<object?>)col.Props["data"]!;
        Assert.Equal(3.0, data[0]);
        Assert.Equal(-1.0, data[1]);
        Assert.Equal(1.0, data[2]); // 1.005 * 100 is 100.49999999999999 in binary, as in JavaScript
        Assert.True(OpenUiConformanceTests.DeepEquals(new List<object?> { 1.0, new List<object?> { 3.0 } }, data[3]));
    }

    [Fact]
    public void EveryStreamedChunkRendersWithoutErrors()
    {
        // language.md Appendix A, chunk by chunk: every frame a valid page, no errors, no placeholders.
        string[] chunks =
        [
            "root = Stack([header, kpis])\nheader = Te",
            "xt(\"Tickets\", \"heading\")\nkpis = Stack([open",
            ", closed])\nopen = Metric(\"Open\", @Count(@Filter(tickets.rows, \"status\", \"==\", \"open\")))\n",
            "closed = Metric(\"Closed\", 8)\ntickets = Query(\"listTickets\", {}, { rows: [] })\n",
        ];
        var stream = new OuiStreamParser();
        var lib = OpenUiConformanceTests.Library();
        var counts = new List<int>();
        foreach (var c in chunks)
        {
            var r = OuiEvaluator.Evaluate(stream.Push(c), lib, streaming: true);
            Assert.NotNull(r.Root);
            Assert.Empty(r.Errors);
            counts.Add(Children(r).Count);
        }
        Assert.Equal([0, 2, 2, 2], counts); // chunk 1: header is the pending reference "Te", kpis not yet there
    }

    [Fact]
    public void PendingClosedStatementDoesNotReplaceCompleted()
    {
        var stream = new OuiStreamParser();
        stream.Push("root = Stack([t])\nt = Text(\"done\")\nx = 1\nt = Text(\"aga");
        var r = OuiEvaluator.Evaluate(stream.Push("in"), OpenUiConformanceTests.Library(), streaming: true);
        Assert.Equal("done", ((OuiComponent)Children(r)[0]!).Props["text"]);
        var end = OuiEvaluator.Evaluate(stream.End(), OpenUiConformanceTests.Library());
        Assert.Equal("again", ((OuiComponent)Children(end)[0]!).Props["text"]);
        Assert.True(end.Incomplete);
    }

    [Fact]
    public void ValidationPatternTimesOutInsteadOfHanging()
    {
        var rules = new OuiObject { ["pattern"] = "^(a+)+$" };
        Assert.Equal("pattern", OuiValidation.FirstFailure(rules, new string('a', 40) + "!"));
    }
}
