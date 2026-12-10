using System.Text.Json;
using System.Text.RegularExpressions;
using MainframeHarness.Core.OpenUi;

namespace MainframeHarness.Core.Tests.OpenUi;

/// <summary>OpenUI Lang 1.0 conformance, level 1 (program cases), as spec/fixtures/1.0/README.md describes.
/// Level 2 (interactions.json) needs the session's action runner and is checked with it.</summary>
public sealed partial class OpenUiConformanceTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "OpenUi", "fixtures", "1.0");

    internal static OuiLibrary Library()
    {
        var lib = OuiLibrary.FromJson(File.ReadAllText(Path.Combine(Root, "library.json")));
        lib.FunctionImpls["Upper"] = a => (a["text"] as string)?.ToUpperInvariant();
        return lib;
    }

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var dir in Directory.GetDirectories(Root).SelectMany(Directory.GetDirectories).Order(StringComparer.Ordinal))
            if (File.Exists(Path.Combine(dir, "expected.json")))
                data.Add(Path.GetRelativePath(Root, dir));
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Fixture(string name)
    {
        var dir = Path.Combine(Root, name);
        var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "expected.json"))).RootElement;
        var chunksFile = Path.Combine(dir, "chunks.json");
        string text;
        if (File.Exists(chunksFile))
        {
            var chunks = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(chunksFile))!;
            var stream = new OuiStreamParser();
            foreach (var c in chunks)
                stream.Push(c);
            Check(expected, Evaluate(stream.End()), null, "streamed");
            text = string.Concat(chunks);
        }
        else
            text = File.ReadAllText(Path.Combine(dir, "input.oui"));
        var patchFile = Path.Combine(dir, "patch.oui");
        if (File.Exists(patchFile))
            text = OuiEdit.Merge(text, File.ReadAllText(patchFile));
        var result = Evaluate(OuiProgram.Parse(text));
        Check(expected, result, text, "batch");

        if (name.Contains("-roundtrip-", StringComparison.Ordinal) && result.Root is { } root)
        {
            var again = Evaluate(OuiProgram.Parse(OuiSerializer.Serialize(root, Library())));
            Assert.True(DeepEquals(Canon(root), Canon(again.Root)), "round trip changed the tree");
        }
    }

    public static TheoryData<string> StreamedCases()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(Root, "chunks.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            data.Add(Path.GetRelativePath(Root, Path.GetDirectoryName(file)!));
        return data;
    }

    [Theory]
    [MemberData(nameof(StreamedCases))]
    public void Streaming(string name)
    {
        // Every prefix evaluates without a fatal error, and the finished stream equals parsing the whole text.
        var chunks = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(Path.Combine(Root, name, "chunks.json")))!;
        var stream = new OuiStreamParser();
        foreach (var c in chunks)
        {
            var partial = OuiEvaluator.Evaluate(stream.Push(c), Library(), streaming: true);
            Assert.False(partial.Fatal, $"fatal after {c}: {string.Join(", ", partial.Errors.Select(e => e.Code))}");
        }
        var streamed = Evaluate(stream.End());
        var batch = Evaluate(OuiProgram.Parse(string.Concat(chunks)));
        Assert.True(DeepEquals(Canon(batch.Root), Canon(streamed.Root)));
        Assert.Equal(batch.Errors.Select(e => e.Code).Order(), streamed.Errors.Select(e => e.Code).Order());
    }

    [Fact]
    public void ValidationRules()
    {
        var file = Path.Combine(Root, "state", "005-validation-rules", "validation.json");
        var cases = JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("cases");
        foreach (var c in cases.EnumerateArray())
        {
            var rules = (OuiObject)OuiLibrary.FromJson(c.GetProperty("rules"))!;
            var value = OuiLibrary.FromJson(c.GetProperty("value"));
            var valid = OuiValidation.FirstFailure(rules, value) is null;
            Assert.True(valid == c.GetProperty("valid").GetBoolean(), $"{c.GetProperty("rules")} {c.GetProperty("value")}: expected valid={c.GetProperty("valid")}");
        }
    }

    private static OuiResult Evaluate(OuiProgram program) => OuiEvaluator.Evaluate(program, Library());

    private static void Check(JsonElement expected, OuiResult r, string? mergedText, string how)
    {
        var errors = string.Join(", ", r.Errors.Select(e => $"{e.Code}@{e.StatementId}{e.Path}"));
        var expectedRoot = OuiLibrary.FromJson(expected.GetProperty("root"));
        Assert.True(DeepEquals(expectedRoot, Canon(r.Root)),
            $"{how} root\nexpected: {expected.GetProperty("root")}\nactual:   {JsonSerializer.Serialize(ToJson(Canon(r.Root)))}\nerrors: {errors}");

        // errors: a multiset; an expected entry without statementId matches any statement.
        var actual = r.Errors.ToList();
        foreach (var e in expected.GetProperty("errors").EnumerateArray())
        {
            var code = e.GetProperty("code").GetString();
            var id = e.TryGetProperty("statementId", out var s) ? s.GetString() : null;
            var match = actual.FindIndex(a => a.Code == code && (id is null || a.StatementId == id));
            Assert.True(match >= 0, $"{how}: missing error {code}@{id}; got {errors}");
            actual.RemoveAt(match);
        }
        Assert.True(actual.Count == 0, $"{how}: unexpected errors {string.Join(", ", actual.Select(a => $"{a.Code}@{a.StatementId}{a.Path}"))}");

        Assert.Equal(Names(expected, "unresolved"), r.Unresolved.Order().ToList());
        Assert.Equal(Names(expected, "orphans"), r.Orphans.Order().ToList());
        Assert.Equal(expected.GetProperty("incomplete").GetBoolean(), r.Incomplete);
        if (expected.TryGetProperty("state", out var state))
            Assert.True(DeepEquals(OuiLibrary.FromJson(state), r.State), $"{how} state: {JsonSerializer.Serialize(ToJson(r.State))}");
        if (expected.TryGetProperty("statements", out var statements) && mergedText is not null)
            Assert.Equal(statements.EnumerateArray().Select(x => x.GetString()!).ToList(),
                mergedText.Split('\n').Select(l => StatementName().Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value).ToList());
        if (expected.TryGetProperty("errorObjects", out var objects))
            foreach (var o in objects.EnumerateArray())
                Assert.Contains(r.Errors, e => o.EnumerateObject().All(p => p.Value.GetString() == p.Name switch
                {
                    "source" => e.Source,
                    "code" => e.Code,
                    "statementId" => e.StatementId,
                    "component" => e.Component,
                    "path" => e.Path,
                    _ => null,
                }));
    }

    private static List<string> Names(JsonElement e, string key) =>
        e.GetProperty(key).EnumerateArray().Select(x => x.GetString()!).Order().ToList();

    // The fixtures' summary form (README "How the tree is summarized") in the same value model FromJson gives.
    internal static object? Canon(object? v) => v switch
    {
        OuiComponent c => new OuiObject
        {
            ["type"] = c.Type,
            ["props"] = c.Props.Where(p => p.Value is not null).Aggregate(new OuiObject(), (o, p) => { o[p.Key] = Canon(p.Value); return o; }),
        },
        OuiAction a => new OuiObject
        {
            ["actions"] = a.Steps.Select(s => (object?)new OuiObject { ["action"] = s.Name, ["args"] = s.Args.Select(Canon).ToList() }).ToList(),
        },
        OuiBinding b => new OuiObject { ["$binding"] = b.Name },
        List<object?> l => l.Select(Canon).ToList(),
        OuiObject o => o.Aggregate(new OuiObject(), (n, p) => { n[p.Key] = Canon(p.Value); return n; }),
        _ => v,
    };

    // Objects compare as key sets: the fixtures' key order follows JavaScript (integer keys first), which the
    // harness does not need.
    internal static bool DeepEquals(object? a, object? b) => (a, b) switch
    {
        (null, null) => true,
        (double x, double y) => x == y,
        (List<object?> x, List<object?> y) => x.Count == y.Count && x.Zip(y).All(p => DeepEquals(p.First, p.Second)),
        (OuiObject x, OuiObject y) => x.Count == y.Count && x.All(p => y.TryGetValue(p.Key, out var o) && DeepEquals(p.Value, o)),
        _ => Equals(a, b),
    };

    private static object? ToJson(object? v) => v switch
    {
        List<object?> l => l.Select(ToJson).ToList(),
        OuiObject o => o.ToDictionary(p => p.Key, p => ToJson(p.Value)),
        _ => v,
    };

    [GeneratedRegex(@"^(\$?[A-Za-z_][A-Za-z0-9_]*) =")]
    private static partial Regex StatementName();
}
