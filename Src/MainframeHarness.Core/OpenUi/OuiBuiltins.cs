using System.Globalization;

namespace MainframeHarness.Core.OpenUi;

/// <summary>The built-ins of language.md §3.4 that are more than one line.</summary>
internal static class OuiBuiltins
{
    // A dot path ("customer.name") read element by element; "" is the value itself.
    private static object? Path(object? v, string path)
    {
        if (path.Length == 0)
            return v;
        foreach (var part in path.Split('.'))
            v = v switch
            {
                OuiObject o => o.GetValueOrDefault(part),
                List<object?> a when int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < a.Count => a[i],
                _ => null,
            };
        return v;
    }

    public static List<object?> Filter(object? array, string field, object? op, object? value)
    {
        if (array is not List<object?> items)
            return [];
        return items.Where(x =>
        {
            var f = Path(x, field);
            return (op as string ?? "==") switch
            {
                "==" => OuiJs.LooseEquals(f, value),
                "!=" => !OuiJs.LooseEquals(f, value),
                ">" => OuiJs.ToNumber(f) > OuiJs.ToNumber(value),
                "<" => OuiJs.ToNumber(f) < OuiJs.ToNumber(value),
                ">=" => OuiJs.ToNumber(f) >= OuiJs.ToNumber(value),
                "<=" => OuiJs.ToNumber(f) <= OuiJs.ToNumber(value),
                "contains" => OuiJs.ToJsString(f).Contains(OuiJs.ToJsString(value), StringComparison.Ordinal),
                _ => false,
            };
        }).ToList();
    }

    // Stable. Numbers (or numeric strings) on both sides compare as numbers; otherwise the string forms compare with
    // locale collation, as ECMAScript localeCompare does (ICU: "a" < "b" < "B" < "é" < "Z").
    public static object? Sort(object? array, string field, bool descending)
    {
        if (array is not List<object?> items)
            return array;
        var collation = CultureInfo.InvariantCulture.CompareInfo;
        int Compare(object? a, object? b)
        {
            if (IsNumeric(a) && IsNumeric(b))
                return OuiJs.ToNumber(a).CompareTo(OuiJs.ToNumber(b));
            return collation.Compare(OuiJs.ToJsString(a), OuiJs.ToJsString(b), CompareOptions.None);
        }
        var keyed = items.Select(x => Path(x, field)).ToList();
        var order = Enumerable.Range(0, items.Count).ToList();
        // List.Sort is not stable: break ties by the original index.
        order.Sort((i, j) =>
        {
            var c = Compare(keyed[i], keyed[j]);
            return c != 0 ? (descending ? -c : c) : i.CompareTo(j);
        });
        return order.Select(i => items[i]).ToList();
    }

    private static bool IsNumeric(object? v) =>
        v is double || (v is string s && s.Trim().Length > 0 && !double.IsNaN(OuiJs.StringToNumber(s)));

    // @Round, @Abs, @Floor, @Ceil: a number, or a list of the same shape with every element mapped.
    public static object? Map(object? v, Func<double, double> f) =>
        v is List<object?> list ? list.Select(x => Map(x, f)).ToList() : Normalize(f(OuiJs.ToNumber(v)));

    private static double Normalize(double d) => double.IsNaN(d) ? 0 : d == 0 ? 0 : d;
}
