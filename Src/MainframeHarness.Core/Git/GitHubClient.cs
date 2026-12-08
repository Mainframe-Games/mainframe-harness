using System.Text.Json;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Git;

public sealed record PullRequest(int Number, string Title, string Url, string State, bool IsDraft, string HeadRefName);

/// <summary><paramref name="Bucket"/>: pass, fail, pending, skipping or cancel.</summary>
public sealed record CheckRun(string Name, string State, string Bucket, string? Link);

/// <summary><paramref name="Overall"/>: "fail" when any check failed or was cancelled, else "pending", else "pass", else "none".</summary>
public sealed record CheckSummary(int Passed, int Failed, int Pending, string Overall)
{
    public static CheckSummary From(IEnumerable<CheckRun> checks)
    {
        int pass = 0, fail = 0, pending = 0;
        foreach (var c in checks)
        {
            switch (c.Bucket)
            {
                case "pass": pass++; break;
                case "fail" or "cancel": fail++; break;
                case "pending": pending++; break;
            }
        }

        return new CheckSummary(pass, fail, pending, fail > 0 ? "fail" : pending > 0 ? "pending" : pass > 0 ? "pass" : "none");
    }
}

/// <summary>Pull requests and checks of a repository through the <c>gh</c> CLI.</summary>
public sealed class GitHubClient(string repoPath, ProcessRunner? runner = null)
{
    private readonly ProcessRunner _runner = runner ?? ProcessRunner.Default;

    /// <summary>The pull request of the current branch, or null when there is none or gh fails.</summary>
    public async Task<PullRequest?> CurrentPullRequestAsync()
    {
        var r = await _runner.RunAsync("gh", ["pr", "view", "--json", "number,title,url,state,isDraft,headRefName"], repoPath).ConfigureAwait(false);
        return r.Success ? ParsePullRequest(r.StdOut) : null;
    }

    public async Task<IReadOnlyList<CheckRun>> ChecksAsync(int number)
    {
        // gh exits 8 while checks are pending; the JSON is still on stdout.
        var r = await _runner.RunAsync("gh", ["pr", "checks", number.ToString(System.Globalization.CultureInfo.InvariantCulture), "--json", "name,state,bucket,link"], repoPath).ConfigureAwait(false);
        return ParseChecks(r.StdOut);
    }

    /// <summary>Opens a pull request for the current branch, title and body from its commits. <see cref="GitResult.Output"/> holds the URL.</summary>
    public async Task<GitResult> CreatePullRequestAsync() =>
        GitResult.From(await _runner.RunAsync("gh", ["pr", "create", "--fill"], repoPath).ConfigureAwait(false));

    internal static PullRequest? ParsePullRequest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var e = doc.RootElement;
            return new PullRequest(e.GetProperty("number").GetInt32(), Str(e, "title"), Str(e, "url"), Str(e, "state"),
                e.TryGetProperty("isDraft", out var d) && d.ValueKind == JsonValueKind.True, Str(e, "headRefName"));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static IReadOnlyList<CheckRun> ParseChecks(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            return doc.RootElement.EnumerateArray()
                .Select(e => new CheckRun(Str(e, "name"), Str(e, "state"), Str(e, "bucket"),
                    e.TryGetProperty("link", out var l) && l.ValueKind == JsonValueKind.String && l.GetString() is { Length: > 0 } s ? s : null))
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
