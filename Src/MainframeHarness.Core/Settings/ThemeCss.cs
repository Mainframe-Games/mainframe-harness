using System.Text;
using System.Text.RegularExpressions;

namespace MainframeHarness.Core.Settings;

/// <summary>
/// Builds a theme's stylesheet from <c>harness.rcss</c>. RCSS has no variables, so a theme cannot be a handful of
/// declarations: instead this takes the hand-written sheet, keeps only the rules that mention a colour the theme
/// replaces, and substitutes it. The result is linked after <c>harness.rcss</c>, where the same selectors win, so
/// <c>harness.rcss</c> stays the only sheet anyone edits and a theme is a palette, not a copy to keep in step.
/// </summary>
public static partial class ThemeCss
{
    /// <summary>The generated sheet, next to <c>main.rml</c>, which links it after <c>harness.rcss</c>.</summary>
    public const string FileName = "theme.rcss";

    private const string Header = "/* Generated from harness.rcss: do not edit. Settings writes it when the theme changes. */\n";

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex("#([0-9a-fA-F]{6})([0-9a-fA-F]{2})?")]
    private static partial Regex Hex();

    /// <summary>
    /// The sheet for <paramref name="theme"/> over <paramref name="baseCss"/> (the text of <c>harness.rcss</c>).
    /// A theme that replaces nothing, such as <see cref="Themes.Mainframe"/>, gives a sheet with no rules.
    /// </summary>
    public static string Generate(string baseCss, Theme theme)
    {
        var sb = new StringBuilder(Header);
        if (theme.Colors.Count == 0)
            return sb.ToString();

        // Comments are dropped first: one holding a brace would split a rule in two.
        var css = Comment().Replace(baseCss, "");
        var at = 0;
        while (true)
        {
            var open = css.IndexOf('{', at);
            if (open < 0)
                break;
            var close = css.IndexOf('}', open);
            if (close < 0)
                break; // An unclosed rule: the rest is not a rule, and harness.rcss alone still looks right.
            var rule = css[at..(close + 1)];
            at = close + 1;
            var themed = Hex().Replace(rule, m =>
                theme.Colors.TryGetValue("#" + m.Groups[1].Value.ToLowerInvariant(), out var to) ? to + m.Groups[2].Value : m.Value);
            if (!string.Equals(themed, rule, StringComparison.Ordinal))
                sb.Append(themed.Trim()).Append('\n');
        }

        return sb.ToString();
    }
}
