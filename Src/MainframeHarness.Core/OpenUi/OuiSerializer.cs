using System.Text;
using System.Text.Json;

namespace MainframeHarness.Core.OpenUi;

/// <summary>A rendered tree back to source text (language.md §9.2).</summary>
public static class OuiSerializer
{
    // shortcut: the whole tree is one inline root statement; the spec's form gives every named component its own
    // statement, which needs the statement names kept on the tree. Upgrade if a caller needs readable output.
    public static string Serialize(OuiComponent root, OuiLibrary library) => "root = " + Write(root, library);

    private static string Write(object? v, OuiLibrary lib) => v switch
    {
        null => "null",
        string s => JsonSerializer.Serialize(s, OuiJsonContext.Default.String),
        double d => OuiJs.NumberToString(d),
        bool b => b ? "true" : "false",
        OuiBinding b => b.Name,
        List<object?> list => "[" + string.Join(", ", list.Select(x => Write(x, lib))) + "]",
        OuiObject o => "{" + string.Join(", ", o.Select(p => Key(p.Key) + ": " + Write(p.Value, lib))) + "}",
        OuiAction a when a.Steps.Count == 1 => Step(a.Steps[0], lib),
        OuiAction a => "Action([" + string.Join(", ", a.Steps.Select(x => Step(x, lib))) + "])",
        OuiComponent c => Component(c, lib),
        _ => "null",
    };

    private static string Component(OuiComponent c, OuiLibrary lib)
    {
        var props = lib.Components.TryGetValue(c.Type, out var def) ? def.Props.Select(p => p.Name).ToList() : c.Props.Keys.ToList();
        var args = props.Select(p => c.Props.TryGetValue(p, out var v) ? Write(v, lib) : "null").ToList();
        while (args.Count > 0 && args[^1] == "null")
            args.RemoveAt(args.Count - 1);
        return c.Type + "(" + string.Join(", ", args) + ")";
    }

    // Set, Reset and Run name their targets: written raw, not as strings.
    private static string Step(OuiActionStep s, OuiLibrary lib)
    {
        var args = s.Name switch
        {
            "Set" => s.Args.Select((a, i) => i == 0 ? a as string ?? "null" : Write(a, lib)),
            "Reset" or "Run" => s.Args.Select(a => a as string ?? "null"),
            _ => s.Args.Select(a => Write(a, lib)),
        };
        return "@" + s.Name + "(" + string.Join(", ", args) + ")";
    }

    private static string Key(string k)
    {
        var plain = k.Length > 0 && (char.IsAsciiLetter(k[0]) || k[0] == '_') && k.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
        return plain ? k : JsonSerializer.Serialize(k, OuiJsonContext.Default.String);
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class OuiJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
