using System.Globalization;

namespace MainframeHarness.Core.Claude;

/// <summary>How a turn is described to a person: how long it took, how many tokens it moved, what it cost.</summary>
public static class TurnSummary
{
    /// <summary>"3.3s", "2m 34s", "2h 02m 34s" — hours only once there are some.</summary>
    public static string Duration(long milliseconds)
    {
        var span = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        if (span.TotalSeconds < 60)
            return span.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s";
        if (span.TotalHours < 1)
            return $"{span.Minutes}m {span.Seconds:00}s";
        return $"{(int)span.TotalHours}h {span.Minutes:00}m {span.Seconds:00}s";
    }

    /// <summary>Like <see cref="Duration"/>, but whole seconds: a clock that ticks once a second, not ten times.</summary>
    public static string Elapsed(long milliseconds)
    {
        var span = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        return span.TotalSeconds < 60 ? $"{(int)span.TotalSeconds}s" : Duration(milliseconds);
    }

    /// <summary>"999", "29.1k", "1.3M" — token counts at a glance.</summary>
    public static string Tokens(long count)
    {
        if (count < 1000)
            return count.ToString(CultureInfo.InvariantCulture);
        if (count < 1_000_000)
            return (count / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "k";
        return (count / 1_000_000.0).ToString("0.0", CultureInfo.InvariantCulture) + "M";
    }

    /// <summary>The line under a finished turn: "2m 34s · 120.0k in · 900 out · $0.0332"; no cost where the agent reports none.</summary>
    public static string Line(long milliseconds, TokenUsage? usage, decimal? costUsd)
    {
        var parts = new List<string> { Duration(milliseconds) };
        if (usage is { } u)
            parts.Add($"{Tokens(u.ContextTokens)} in · {Tokens(u.Output)} out");
        if (costUsd is { } cost)
            parts.Add("$" + cost.ToString("0.####", CultureInfo.InvariantCulture));
        return string.Join(" · ", parts);
    }
}
