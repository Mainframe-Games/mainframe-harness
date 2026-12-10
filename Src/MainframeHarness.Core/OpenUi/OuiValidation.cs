using System.Text.RegularExpressions;

namespace MainframeHarness.Core.OpenUi;

/// <summary>Input validation rules (language.md §5.4).</summary>
public static partial class OuiValidation
{
    /// <summary>The first rule <paramref name="value"/> fails, or null when it passes them all. Every rule but
    /// <c>required</c> skips empty values.</summary>
    public static string? FirstFailure(OuiObject rules, object? value)
    {
        var empty = value is null || value is string { Length: 0 } || value is List<object?> { Count: 0 } || value is OuiObject { Count: 0 };
        foreach (var (rule, arg) in rules)
        {
            if (rule == "required")
            {
                if (OuiJs.Truthy(arg) && empty)
                    return rule;
                continue;
            }
            if (empty)
                continue;
            var text = OuiJs.ToJsString(value);
            var length = value is List<object?> list ? list.Count : text.Length;
            var pass = rule switch
            {
                "email" => !OuiJs.Truthy(arg) || Email().IsMatch(text),
                "url" => !OuiJs.Truthy(arg) || (Uri.TryCreate(text, UriKind.Absolute, out var u) && u.Host.Length > 0),
                "numeric" => !OuiJs.Truthy(arg) || (value is double d ? !double.IsNaN(d) : text.Trim().Length > 0 && ParseFloatPrefix().IsMatch(text)),
                "minLength" => length >= OuiJs.ToNumber(arg),
                "maxLength" => length <= OuiJs.ToNumber(arg),
                "min" => OuiJs.ToNumber(value) >= OuiJs.ToNumber(arg),
                "max" => OuiJs.ToNumber(value) <= OuiJs.ToNumber(arg),
                "pattern" => Pattern(arg as string ?? "", text),
                _ => true,
            };
            if (!pass)
                return rule;
        }
        return null;
    }

    // The pattern comes from the model: a timeout keeps a catastrophic one from hanging the UI. A pattern that does
    // not compile or times out fails the value.
    private static bool Pattern(string pattern, string text)
    {
        try
        {
            return Regex.IsMatch(text, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(50));
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$")]
    private static partial Regex Email();

    // ECMAScript parseFloat is not NaN: a numeric prefix after leading whitespace ("12abc" passes).
    [GeneratedRegex(@"^\s*[+-]?(Infinity|\d+\.?\d*([eE][+-]?\d+)?|\.\d+([eE][+-]?\d+)?)")]
    private static partial Regex ParseFloatPrefix();
}
