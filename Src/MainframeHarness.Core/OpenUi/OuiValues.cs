using System.Globalization;
using System.Text;

namespace MainframeHarness.Core.OpenUi;

// Runtime values of OpenUI Lang (language.md §3.1): null, double, string, bool, List<object?> (array), OuiObject,
// OuiComponent, OuiAction and OuiBinding. Arrays and objects are plain .NET collections so tests and renderers read
// them directly.

/// <summary>An object value. Keys keep insertion order.</summary>
public sealed class OuiObject : Dictionary<string, object?>
{
    public OuiObject() : base(StringComparer.Ordinal) { }
}

/// <summary>A rendered component: its library type and the props that are present (null props are left out).</summary>
public sealed class OuiComponent(string type)
{
    public string Type { get; } = type;
    public OuiObject Props { get; } = new();

    /// <summary>The statement this component is the value of, when it is one (the fixtures address nodes by it).</summary>
    public string? Statement { get; internal set; }
}

/// <summary>One step of an action: <c>ToAssistant</c>, <c>OpenUrl</c>, <c>Set</c>, <c>Reset</c>, <c>Run</c> or a custom
/// action, with its arguments as the fixtures summarize them (language.md §6.3).</summary>
public sealed record OuiActionStep(string Name, IReadOnlyList<object?> Args)
{
    /// <summary>For <c>Set</c>: the value expression, evaluated again when the action runs.</summary>
    internal OuiExpr? Deferred { get; init; }

    /// <summary>The <c>@Each</c> loop variables the action was built under, for <see cref="Deferred"/>.</summary>
    internal IReadOnlyDictionary<string, object?>? Scope { get; init; }

    /// <summary>For a custom action: false when an argument was invalid, so the action does nothing.</summary>
    public bool Valid { get; init; } = true;
}

/// <summary>An <c>Action([...])</c>: the steps run in order. Every action call is one of these with one step.</summary>
public sealed class OuiAction(IReadOnlyList<OuiActionStep> steps)
{
    public IReadOnlyList<OuiActionStep> Steps { get; } = steps;
}

/// <summary>A <c>$variable</c> passed to a bindable prop: a two-way binding (language.md §5.2).</summary>
public sealed record OuiBinding(string Name);

/// <summary>The value coercions of language.md §3.1, which follow ECMA-262 exactly.</summary>
public static class OuiJs
{
    /// <summary>The spec's <c>toNumber</c>: numbers, numeric strings and true; NaN and everything else is 0.</summary>
    public static double ToNumber(object? v) => v switch
    {
        double d => double.IsNaN(d) ? 0 : d,
        string s => StringToNumber(s) is var n && double.IsNaN(n) ? 0 : n,
        bool b => b ? 1 : 0,
        _ => 0,
    };

    /// <summary>ECMA-262 ToNumber, NaN included (loose equality needs it).</summary>
    internal static double JsToNumber(object? v) => v switch
    {
        double d => d,
        string s => StringToNumber(s),
        bool b => b ? 1 : 0,
        null => 0,
        _ => StringToNumber(ToJsString(v)),
    };

    /// <summary>ECMA-262 StringToNumber: trimmed, empty is 0, decimal, Infinity, 0x / 0o / 0b; anything else NaN.</summary>
    public static double StringToNumber(string s)
    {
        var t = s.Trim(JsWhitespace);
        if (t.Length == 0)
            return 0;
        if (t.Length > 2 && t[0] == '0' && (t[1] | 0x20) is 'x' or 'o' or 'b')
        {
            var radix = (t[1] | 0x20) switch { 'x' => 16, 'o' => 8, _ => 2 };
            double r = 0;
            foreach (var c in t.AsSpan(2))
            {
                var d = char.IsAsciiDigit(c) ? c - '0' : char.IsAsciiLetter(c) ? (c | 0x20) - 'a' + 10 : 99;
                if (d >= radix)
                    return double.NaN;
                r = r * radix + d;
            }
            return r;
        }
        var body = t.AsSpan(t[0] is '+' or '-' ? 1 : 0);
        if (body.SequenceEqual("Infinity"))
            return t[0] == '-' ? double.NegativeInfinity : double.PositiveInfinity;
        // StrDecimalLiteral: digits with an optional fraction and exponent; ".5" and "5." are allowed.
        var i = 0;
        var digits = 0;
        while (i < body.Length && char.IsAsciiDigit(body[i])) { i++; digits++; }
        if (i < body.Length && body[i] == '.')
        {
            i++;
            while (i < body.Length && char.IsAsciiDigit(body[i])) { i++; digits++; }
        }
        if (digits == 0)
            return double.NaN;
        if (i < body.Length && (body[i] | 0x20) == 'e')
        {
            i++;
            if (i < body.Length && body[i] is '+' or '-')
                i++;
            var exp = 0;
            while (i < body.Length && char.IsAsciiDigit(body[i])) { i++; exp++; }
            if (exp == 0)
                return double.NaN;
        }
        if (i != body.Length)
            return double.NaN;
        return double.Parse(t, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    // The JavaScript WhiteSpace and LineTerminator code points that String.prototype.trim removes.
    private static readonly char[] JsWhitespace =
        [.. " \t\n\v\f\r\u00a0\u1680\u202f\u205f\u3000\ufeff", .. Enumerable.Range(0x2000, 11).Select(c => (char)c), (char)0x2028, (char)0x2029];

    /// <summary>ECMA-262 ToBoolean. Arrays, objects, components and actions are truthy.</summary>
    public static bool Truthy(object? v) => v switch
    {
        null => false,
        bool b => b,
        double d => d != 0 && !double.IsNaN(d),
        string s => s.Length > 0,
        _ => true,
    };

    /// <summary>ECMA-262 Number::toString: the shortest round-trip digits, exponent form outside 1e-7 .. 1e21.</summary>
    public static string NumberToString(double d)
    {
        if (double.IsNaN(d))
            return "NaN";
        if (double.IsInfinity(d))
            return d > 0 ? "Infinity" : "-Infinity";
        if (d == 0)
            return "0";
        // .NET's "R" gives the shortest round-trip digits; re-lay them out by JavaScript's rules.
        var (digits, n) = Decompose(Math.Abs(d).ToString("R", CultureInfo.InvariantCulture));
        var k = digits.Length;
        var sb = new StringBuilder();
        if (d < 0)
            sb.Append('-');
        if (k <= n && n <= 21)
            sb.Append(digits).Append('0', n - k);
        else if (0 < n && n <= 21)
            sb.Append(digits, 0, n).Append('.').Append(digits, n, k - n);
        else if (-6 < n && n <= 0)
            sb.Append("0.").Append('0', -n).Append(digits);
        else
        {
            sb.Append(digits[0]);
            if (k > 1)
                sb.Append('.').Append(digits, 1, k - 1);
            sb.Append('e').Append(n - 1 >= 0 ? "+" : "-").Append(Math.Abs(n - 1).ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    // "123.45" → ("12345", 3); "1.5E-07" → ("15", -6): digits without leading/trailing zeros and the position of the
    // decimal point (value = 0.digits × 10^n).
    private static (string Digits, int N) Decompose(string s)
    {
        var e = s.IndexOfAny(['E', 'e']);
        var exp = e < 0 ? 0 : int.Parse(s.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var mantissa = e < 0 ? s : s[..e];
        var dot = mantissa.IndexOf('.');
        var intPart = dot < 0 ? mantissa : mantissa[..dot];
        var frac = dot < 0 ? "" : mantissa[(dot + 1)..];
        var all = intPart + frac;
        var n = intPart.Length + exp;
        var lead = 0;
        while (lead < all.Length - 1 && all[lead] == '0') { lead++; n--; }
        all = all[lead..].TrimEnd('0');
        return (all.Length == 0 ? "0" : all, n);
    }

    /// <summary>ECMA-262 ToString, with null as "" where the spec says so (string <c>+</c>, sort keys).</summary>
    public static string ToJsString(object? v) => v switch
    {
        null => "",
        string s => s,
        double d => NumberToString(d),
        bool b => b ? "true" : "false",
        List<object?> a => string.Join(",", a.Select(ToJsString)),
        _ => "[object Object]",
    };

    /// <summary>ECMA-262 IsLooselyEqual over OpenUI values.</summary>
    public static bool LooseEquals(object? a, object? b)
    {
        while (true)
        {
            if (a is null || b is null)
                return a is null && b is null;
            switch (a, b)
            {
                case (double x, double y): return x == y;
                case (string x, string y): return x == y;
                case (bool x, bool y): return x == y;
                case (double, string): return (double)a == JsToNumber(b);
                case (string, double): return JsToNumber(a) == (double)b;
                case (bool x, _): a = x ? 1.0 : 0.0; continue;
                case (_, bool y): b = y ? 1.0 : 0.0; continue;
            }
            var aPrim = a is double or string;
            var bPrim = b is double or string;
            if (!aPrim && !bPrim)
                return ReferenceEquals(a, b);
            // Object vs primitive: ToPrimitive gives its string form.
            if (!aPrim) a = ToJsString(a);
            if (!bPrim) b = ToJsString(b);
        }
    }
}
