using System.Globalization;
using System.Text;

namespace MainframeHarness.Ui;

/// <summary>Helpers for building RML strings: escaping, icons, relative times.</summary>
internal static class Markup
{
    public static string E(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var sb = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&#39;"); break;
                // RmlUi rejects a whole SetRml string that holds a stray {{ or }} (data-expression syntax).
                case '{': sb.Append("&#123;"); break;
                case '}': sb.Append("&#125;"); break;
                case '\t': sb.Append("    "); break;
                case '→': sb.Append("-&gt;"); break;
                case '←': sb.Append("&lt;-"); break;
                default:
                    // The UI fonts have no emoji or symbol glyphs: drop them rather than draw boxes.
                    if (char.IsSurrogate(c) || c == '\uFE0F' || char.GetUnicodeCategory(c) == UnicodeCategory.OtherSymbol)
                        break;
                    if (c >= ' ' || c == '\n')
                        sb.Append(c);
                    break;
            }
        }

        return sb.ToString();
    }

    public static string Icon(string name, string extraClass = "") => $"<img class=\"ic {extraClass}\" src=\"icons/{name}.svg\"/>";

    /// <summary>An attribute pair for click routing: data-action and data-arg.</summary>
    public static string Act(string action, string? arg = null) =>
        arg is null ? $"data-action=\"{action}\"" : $"data-action=\"{action}\" data-arg=\"{E(arg)}\"";

    public static string Ago(DateTimeOffset time)
    {
        var span = DateTimeOffset.Now - time;
        if (span.TotalMinutes < 1) return "now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} h ago";
        if (span.TotalDays < 30) return $"{(int)span.TotalDays} d ago";
        return time.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    }

    public static string Trim(string? text, int max) =>
        string.IsNullOrEmpty(text) ? "" : text.Length <= max ? text : text[..(max - 1)] + "…";

    /// <summary>Status marks as icons: the UI fonts have no check or cross glyphs.</summary>
    public static string Ok => Icon("check", "ic-sm c-green");
    public static string Fail => Icon("x", "ic-sm c-red");
    public static string Pending => "<span class=\"c-amber\">…</span>";

    public static string AheadBehind(int ahead, int behind) =>
        ahead == 0 && behind == 0 ? "up to date" : behind == 0 ? $"{ahead} ahead" : ahead == 0 ? $"{behind} behind" : $"{ahead} ahead, {behind} behind";

    public static readonly string[] LaneColors = ["#38bdf8", "#f59e0b", "#22c55e", "#f472b6", "#a78bfa", "#fb923c", "#2dd4bf", "#e879f9"];
}
