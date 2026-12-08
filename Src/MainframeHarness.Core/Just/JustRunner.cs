using System.Text.Json;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Just;

public sealed record JustRecipe(string Name, string? Doc, IReadOnlyList<string> Parameters);

/// <summary>Lists and runs a project's <c>just</c> recipes.</summary>
public sealed class JustRunner(ProcessRunner? runner = null)
{
    private readonly ProcessRunner _runner = runner ?? ProcessRunner.Default;

    /// <summary>
    /// The public recipes (private ones, <c>_name</c>, left out) from <c>just --dump --dump-format json</c>, falling back to
    /// <c>just --summary</c>. Empty with no justfile or no <c>just</c>.
    /// </summary>
    public async Task<IReadOnlyList<JustRecipe>> ListAsync(string projectPath, CancellationToken cancellationToken = default)
    {
        if (!new[] { "justfile", "Justfile", ".justfile" }.Any(n => File.Exists(Path.Combine(projectPath, n))))
            return [];
        var dump = await _runner.RunAsync("just", ["--dump", "--dump-format", "json"], projectPath, null, cancellationToken)
            .ConfigureAwait(false);
        if (dump.Success && ParseJson(dump.StdOut) is { } recipes)
            return recipes;
        var summary = await _runner.RunAsync("just", ["--summary"], projectPath, null, cancellationToken).ConfigureAwait(false);
        return summary.Success ? ParseSummary(summary.StdOut) : [];
    }

    /// <summary>Runs <c>just recipe args...</c> to the end.</summary>
    public Task<ProcessResult> RunAsync(string projectPath, string recipe, IEnumerable<string> args,
        CancellationToken cancellationToken = default) =>
        _runner.RunAsync("just", args.Prepend(recipe), projectPath, null, cancellationToken);

    /// <summary>Starts <c>just recipe [args]</c> and returns at once; read its output from the <see cref="RunningCommand"/>.</summary>
    public RunningCommand Start(string projectPath, string recipe, IEnumerable<string>? args = null) =>
        RunningCommand.Start("just", (args ?? []).Prepend(recipe), projectPath);

    /// <summary>Null when the text is not just's JSON dump.</summary>
    internal static List<JustRecipe>? ParseJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("recipes", out var recipes)
                || recipes.ValueKind != JsonValueKind.Object)
                return null;
            var list = new List<JustRecipe>();
            foreach (var entry in recipes.EnumerateObject())
            {
                var r = entry.Value;
                var name = r.TryGetProperty("name", out var n) && n.GetString() is { } ns ? ns : entry.Name;
                if (name.StartsWith('_') || r.TryGetProperty("private", out var p) && p.ValueKind == JsonValueKind.True)
                    continue;
                var doc2 = r.TryGetProperty("doc", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                var ps = new List<string>();
                if (r.TryGetProperty("parameters", out var pa) && pa.ValueKind == JsonValueKind.Array)
                    foreach (var param in pa.EnumerateArray())
                        if (param.TryGetProperty("name", out var pn) && pn.GetString() is { } pns)
                            ps.Add(pns);
                list.Add(new JustRecipe(name, doc2, ps));
            }

            return list;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static List<JustRecipe> ParseSummary(string text) =>
        text.Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Where(n => !n.StartsWith('_')).Select(n => new JustRecipe(n, null, [])).ToList();
}
