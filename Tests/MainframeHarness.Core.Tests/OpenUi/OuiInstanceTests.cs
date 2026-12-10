using System.Text.Json;
using MainframeHarness.Core.Claude;
using MainframeHarness.Core.OpenUi;

namespace MainframeHarness.Core.Tests.OpenUi;

/// <summary>The spec's level-2 fixtures (<c>interactions.json</c>): clicks and typing replayed on an
/// <see cref="OuiInstance"/>, then the host events and the state compared.</summary>
public sealed class OuiInstanceTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "OpenUi", "fixtures", "1.0");

    // The harness has no tools: the cases that need a tool to answer are out of scope (docs/design/openui.md).
    private static readonly string[] NeedTools = ["actions/006-query-rerun-on-state", "actions/007-mutation-run"];

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var dir in Directory.GetDirectories(Root).SelectMany(Directory.GetDirectories).Order(StringComparer.Ordinal))
        {
            var name = Path.GetRelativePath(Root, dir).Replace('\\', '/');
            if (File.Exists(Path.Combine(dir, "interactions.json")) && !NeedTools.Contains(name))
                data.Add(name);
        }
        return data;
    }

    [Fact]
    public void EveryInteractionCaseRunsOrIsListed()
    {
        var all = Directory.GetFiles(Root, "interactions.json", SearchOption.AllDirectories).Length;
        Assert.Equal(12, all);
        Assert.Equal(all - NeedTools.Length, Cases().Count);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Fixture(string name)
    {
        var dir = Path.Combine(Root, name);
        var ui = new OuiInstance(File.ReadAllText(Path.Combine(dir, "input.oui")), OpenUiConformanceTests.Library());
        var spec = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "interactions.json"))).RootElement;
        var events = new List<OuiEvent>();
        foreach (var step in spec.GetProperty("interactions").EnumerateArray())
        {
            if (step.TryGetProperty("click", out var click))
                events.AddRange(ui.Click(Node(ui, click.GetString()!)));
            else if (step.TryGetProperty("type", out var type))
                ui.Input(Node(ui, type[0].GetString()!), type[1].GetString());
        }

        var expected = spec.GetProperty("expected");
        var want = expected.GetProperty("events").EnumerateArray().ToList();
        Assert.Equal(want.Count, events.Count);
        for (var i = 0; i < want.Count; i++)
        {
            // An expected event names only the fields it checks.
            var got = new OuiObject
            {
                ["type"] = events[i].Type,
                ["humanFriendlyMessage"] = events[i].HumanFriendlyMessage,
                ["params"] = events[i].Params,
                ["formName"] = events[i].FormName,
                ["formState"] = events[i].FormState,
            };
            foreach (var p in want[i].EnumerateObject())
                Assert.True(OpenUiConformanceTests.DeepEquals(OuiLibrary.FromJson(p.Value), got[p.Name]),
                    $"event {i} {p.Name}: {p.Value}");
        }

        if (expected.TryGetProperty("state", out var state))
            foreach (var p in state.EnumerateObject())
                Assert.True(OpenUiConformanceTests.DeepEquals(OuiLibrary.FromJson(p.Value), ui.State.GetValueOrDefault(p.Name)),
                    $"state {p.Name}: {p.Value}");
    }

    [Fact]
    public void ToAssistantSendsState()
    {
        var ui = new OuiInstance("""
            root = Stack([TextInput("branch", "Branch"), Button("Go", @ToAssistant("Create it", {draft: true}))])
            """);
        ui.Input(Node(ui, "TextInput"), "fix/parser");
        var e = Assert.Single(ui.Click(Node(ui, "Button")));
        Assert.Equal("Create it\ncontext: {\"draft\":true}\nbranch: fix/parser", e.ToMessage());
    }

    [Fact]
    public void ButtonWithoutActionSendsItsLabel()
    {
        var ui = new OuiInstance("root = Stack([Button(\"Yes, ship it\")])");
        var e = Assert.Single(ui.Click(Node(ui, "Button")));
        Assert.Equal("continue_conversation", e.Type);
        Assert.Equal("Yes, ship it", e.ToMessage());
    }

    [Theory]
    [InlineData("https://openui.com", true)]
    [InlineData("http://localhost:3000/x", true)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("not a url", false)]
    public void OpenUrlHttpOnly(string url, bool opens)
    {
        var e = new OuiEvent("open_url", "", new OuiObject { ["url"] = url }, null, []);
        Assert.Equal(opens, e.OpenableUrl is not null);
    }

    [Fact]
    public void StateSurvivesAGrowingReply()
    {
        var ui = new OuiInstance("$n = 1\nroot = Stack([Button(\"+\", @Set($n, $n + 1))])");
        ui.Click(Node(ui, "Button"));
        ui.Update("$n = 1\nroot = Stack([Button(\"+\", @Set($n, $n + 1)), Text(\"n\")])");
        Assert.Equal(2.0, ui.State["$n"]);
    }

    [Fact]
    public void FixtureTranscriptRenders()
    {
        // The transcript `--transcript` opens for the theme shots: all 16 components, a stale block, a block that
        // does not parse and an unknown component.
        var items = ClaudeSessionStore.LoadTranscript(Path.Combine(AppContext.BaseDirectory, "OpenUi", "openui-transcript.jsonl"));
        Assert.Equal([TranscriptKind.User, TranscriptKind.Assistant, TranscriptKind.User, TranscriptKind.Assistant], items.Select(i => i.Kind));
        var blocks = items.Where(i => i.Kind == TranscriptKind.Assistant)
            .SelectMany(i => OpenUiBlocks.Split(i.Text)).Where(r => r.IsOpenUi).ToList();
        Assert.Equal(3, blocks.Count);
        var rendered = blocks.Select(b => OpenUiRml.RenderBlock(b.Text, "0:0", stale: false)).ToList();
        Assert.Empty(rendered[0].Result.Errors);
        Assert.Null(rendered[1].Result.Root);
        Assert.Contains("unknown: Sparkline", rendered[2].Rml, StringComparison.Ordinal);
        var types = new HashSet<string>();
        foreach (var r in rendered)
            Collect(r.Result.Root);
        Assert.Superset(OuiLibrary.Harness.Components.Keys.ToHashSet(), types);

        void Collect(object? v)
        {
            if (v is OuiComponent c)
            {
                types.Add(c.Type);
                foreach (var p in c.Props.Values)
                    Collect(p);
            }
            else if (v is List<object?> list)
                list.ForEach(Collect);
        }
    }

    // A component by statement name, or else the first of that type.
    private static OuiComponent Node(OuiInstance ui, string id)
    {
        var all = new List<OuiComponent>();
        Collect(ui.Evaluate().Root);
        return all.FirstOrDefault(c => c.Statement == id) ?? all.First(c => c.Type == id);

        void Collect(object? v)
        {
            if (v is OuiComponent c)
            {
                all.Add(c);
                foreach (var p in c.Props.Values)
                    Collect(p);
            }
            else if (v is List<object?> list)
                list.ForEach(Collect);
        }
    }
}
