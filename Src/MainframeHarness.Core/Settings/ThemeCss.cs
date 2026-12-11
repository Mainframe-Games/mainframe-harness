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

    /// RmlUi fails to load a style sheet holding no rules, and the default theme substitutes nothing, so the sheet
    /// always ends with a rule. No document has a theme-none element, so it never applies to anything.
    private const string NoRules = "theme-none { color: #ffffff; }\n";

    /// <summary>How <c>harness.rcss</c> names its text font; the code font (JetBrains Mono) is never swapped.</summary>
    private const string GeistDeclaration = "font-family: Geist;";

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex("#([0-9a-fA-F]{6})([0-9a-fA-F]{2})?")]
    private static partial Regex Hex();

    /// <summary>
    /// The sheet for <paramref name="theme"/> and <paramref name="font"/> (default <see cref="UiFonts.Geist"/>) over
    /// <paramref name="baseCss"/> (the text of <c>harness.rcss</c>, written in Geist). A theme and font that replace
    /// nothing, such as <see cref="Themes.Mainframe"/> in Geist, give a sheet whose one rule applies to nothing: RmlUi
    /// fails to load a style sheet with no rules at all.
    /// </summary>
    public static string Generate(string baseCss, Theme theme, UiFont? font = null)
    {
        var sb = new StringBuilder(Header);
        var family = (font ?? UiFonts.Geist).Family;
        var swapFont = family != UiFonts.Geist.Family;
        if (theme.Colors.Count == 0 && !swapFont)
            return sb.Append(NoRules).ToString();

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
            if (swapFont)
                themed = themed.Replace(GeistDeclaration, $"font-family: {family};", StringComparison.Ordinal);
            if (!string.Equals(themed, rule, StringComparison.Ordinal))
                sb.Append(themed.Trim()).Append('\n');
        }

        return (sb.Length > Header.Length ? sb : sb.Append(NoRules)).ToString();
    }
}
