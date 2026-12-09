using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Claude;

/// <summary>One of Claude's usage windows: how much of it is spent, and when it starts over.</summary>
public readonly record struct UsageWindow(int Percent, DateTimeOffset? ResetsAt);

/// <summary>
/// The 5-hour and weekly limits the CLI's <c>/usage</c> shows, from the endpoint it calls itself, with the OAuth
/// token it stored. Read only: the harness never refreshes that token, so an expired one simply means no numbers
/// until the CLI renews it.
/// </summary>
public sealed record ClaudeUsage(UsageWindow? FiveHour, UsageWindow? SevenDay, UsageWindow? SevenDayOpus)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<ClaudeUsage?> FetchAsync(ProcessRunner runner, CancellationToken cancellationToken = default)
    {
        if (await TokenAsync(runner, cancellationToken).ConfigureAwait(false) is not { } token)
            return null;
        var host = Environment.GetEnvironmentVariable("ANTHROPIC_BASE_URL") is { Length: > 0 } b
            ? b.TrimEnd('/') : "https://api.anthropic.com";
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{host}/api/oauth/usage?at_wall=1&skip_spend=1");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("anthropic-beta", "oauth-2025-04-20");
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        return response.IsSuccessStatusCode
            ? Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false))
            : null;
    }

    /// <summary>The windows of a usage body; null when it holds none the UI could show.</summary>
    public static ClaudeUsage? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var usage = new ClaudeUsage(Window(root, "five_hour"), Window(root, "seven_day"), Window(root, "seven_day_opus"));
            return usage is { FiveHour: null, SevenDay: null, SevenDayOpus: null } ? null : usage;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static UsageWindow? Window(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var window) || window.ValueKind != JsonValueKind.Object ||
            !window.TryGetProperty("utilization", out var used) || used.ValueKind != JsonValueKind.Number)
            return null;
        // The API reports a fraction of the limit; take a whole percent as one too.
        var fraction = used.GetDouble();
        return new UsageWindow((int)Math.Round(fraction <= 1 ? fraction * 100 : fraction), Reset(window));
    }

    private static DateTimeOffset? Reset(JsonElement window)
    {
        if (!window.TryGetProperty("resets_at", out var at))
            return null;
        if (at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out var epoch))
            return DateTimeOffset.FromUnixTimeSeconds(epoch);
        if (at.ValueKind != JsonValueKind.String || at.GetString() is not { Length: > 0 } text)
            return null;
        if (long.TryParse(text, CultureInfo.InvariantCulture, out var seconds))
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var when) ? when : null;
    }

    /// <summary>The CLI's OAuth token: the login keychain, which macOS keeps current, else its credentials file.</summary>
    private static async Task<string?> TokenAsync(ProcessRunner runner, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsMacOS())
        {
            var keychain = await runner.RunAsync("/usr/bin/security",
                ["find-generic-password", "-s", "Claude Code-credentials", "-w"], Path.GetTempPath(),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (keychain.Success && AccessToken(keychain.StdOut) is { } live)
                return live;
        }

        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", ".credentials.json");
        return File.Exists(file) ? AccessToken(await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false)) : null;
    }

    internal static string? AccessToken(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("claudeAiOauth", out var oauth) &&
                   oauth.TryGetProperty("accessToken", out var token) && token.ValueKind == JsonValueKind.String
                ? token.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
