using System.Text.Json;
using System.Text.RegularExpressions;

namespace MainframeHarness.Core.OpenUi;

public enum OuiPropKind { Any, String, Number, Boolean, Object, Array, Component, ComponentList, Action }

/// <summary>One positional parameter of a component, custom function or custom action.</summary>
public sealed record OuiPropDef(string Name, OuiPropKind Kind, bool Required)
{
    public IReadOnlyList<string>? Enum { get; init; }
    public bool HasDefault { get; init; }
    public object? Default { get; init; }

    /// <summary>A <c>$binding&lt;type&gt;</c> prop: a <c>$variable</c> passed here binds two ways (§5.2).</summary>
    public bool Bindable { get; init; }
}

public sealed record OuiComponentDef(string Name, IReadOnlyList<OuiPropDef> Props, string Signature, string Description);

public sealed record OuiFunctionDef(string Name, IReadOnlyList<OuiPropDef> Params, OuiPropKind Returns, string Signature, string Description);

/// <summary>A component library read from a LibrarySpec (prompt.md §2): the schema is the source of truth for
/// positional order and types; signatures add only <c>$binding</c>.</summary>
public sealed partial class OuiLibrary
{
    public string? Root { get; private init; }
    public Dictionary<string, OuiComponentDef> Components { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, OuiFunctionDef> Functions { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, OuiFunctionDef> Actions { get; } = new(StringComparer.Ordinal);

    /// <summary>One example program per component, for the prompt (a harness extension of the LibrarySpec).</summary>
    public Dictionary<string, string> Examples { get; } = new(StringComparer.Ordinal);

    /// <summary>The v1 library of session replies: 16 components (docs/design/openui.md).</summary>
    public static OuiLibrary Harness => HarnessLibrary.Value;

    private static readonly Lazy<OuiLibrary> HarnessLibrary = new(() =>
    {
        using var stream = typeof(OuiLibrary).Assembly.GetManifestResourceStream("harness-library.json")!;
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    });

    /// <summary>Implementations of the custom functions, keyed by name; each receives its arguments by param name.</summary>
    public Dictionary<string, Func<IReadOnlyDictionary<string, object?>, object?>> FunctionImpls { get; } = new(StringComparer.Ordinal);

    public static OuiLibrary FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var spec = doc.RootElement;
        var schema = spec.GetProperty("schema");
        var defs = schema.TryGetProperty("$defs", out var d) ? d : default;
        var componentNames = schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var actionNames = new HashSet<string>(["ActionExpression", "OpenUrl", "ToAssistant"], StringComparer.Ordinal);
        if (schema.TryGetProperty("actions", out var sa))
            foreach (var a in sa.EnumerateObject())
                actionNames.Add(a.Name);

        var lib = new OuiLibrary { Root = spec.TryGetProperty("root", out var r) ? r.GetString() : null };
        foreach (var name in componentNames)
        {
            var (signature, description) = Meta(spec, "components", name);
            var bindable = BindingProp().Matches(signature).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
            lib.Components[name] = new OuiComponentDef(name, Props(defs.GetProperty(name), componentNames, actionNames, bindable),
                signature, description);
        }
        foreach (var (section, target) in new[] { ("functions", lib.Functions), ("actions", lib.Actions) })
        {
            if (!schema.TryGetProperty(section, out var list))
                continue;
            foreach (var f in list.EnumerateObject())
            {
                var (signature, description) = Meta(spec, section, f.Name);
                var returns = f.Value.TryGetProperty("returns", out var ret) ? Prop("", ret, false, componentNames, actionNames).Kind : OuiPropKind.Any;
                target[f.Name] = new OuiFunctionDef(f.Name, Props(f.Value.GetProperty("params"), componentNames, actionNames, []),
                    returns, signature, description);
            }
        }
        if (spec.TryGetProperty("examples", out var examples))
            foreach (var x in examples.EnumerateObject())
                lib.Examples[x.Name] = x.Value.GetString() ?? "";
        return lib;
    }

    private static (string Signature, string Description) Meta(JsonElement spec, string section, string name) =>
        spec.TryGetProperty(section, out var s) && s.TryGetProperty(name, out var m)
            ? (m.TryGetProperty("signature", out var sig) ? sig.GetString() ?? "" : "", m.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "")
            : ("", "");

    private static List<OuiPropDef> Props(JsonElement obj, HashSet<string> components, HashSet<string> actions, HashSet<string> bindable)
    {
        var required = obj.TryGetProperty("required", out var req) ? req.EnumerateArray().Select(x => x.GetString()!).ToHashSet() : [];
        if (!obj.TryGetProperty("properties", out var props))
            return [];
        return props.EnumerateObject()
            .Select(p => Prop(p.Name, p.Value, required.Contains(p.Name), components, actions) with { Bindable = bindable.Contains(p.Name) })
            .ToList();
    }

    private static OuiPropDef Prop(string name, JsonElement s, bool required, HashSet<string> components, HashSet<string> actions)
    {
        var kind = RefKind(s, components, actions) ?? (s.TryGetProperty("type", out var type) ? type.GetString() switch
        {
            "string" => OuiPropKind.String,
            "number" or "integer" => OuiPropKind.Number,
            "boolean" => OuiPropKind.Boolean,
            "object" => OuiPropKind.Object,
            "array" => s.TryGetProperty("items", out var items) && RefKind(items, components, actions) == OuiPropKind.Component
                ? OuiPropKind.ComponentList
                : OuiPropKind.Array,
            _ => OuiPropKind.Any,
        } : OuiPropKind.Any);
        return new OuiPropDef(name, kind, required)
        {
            Enum = s.TryGetProperty("enum", out var e) ? e.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : null,
            HasDefault = s.TryGetProperty("default", out var def),
            Default = s.TryGetProperty("default", out def) ? FromJson(def) : null,
        };
    }

    // A "$ref" or an "anyOf" of "$ref"s: a component slot when every one names a component, an action slot when
    // every one names an action.
    private static OuiPropKind? RefKind(JsonElement s, HashSet<string> components, HashSet<string> actions)
    {
        List<string> refs = [];
        if (s.TryGetProperty("$ref", out var one))
            refs.Add(one.GetString() ?? "");
        else if (s.TryGetProperty("anyOf", out var any) && any.EnumerateArray().All(x => x.TryGetProperty("$ref", out _)))
            refs.AddRange(any.EnumerateArray().Select(x => x.GetProperty("$ref").GetString() ?? ""));
        if (refs.Count == 0)
            return null;
        var names = refs.Select(x => x[(x.LastIndexOf('/') + 1)..]).ToList();
        return names.All(components.Contains) ? OuiPropKind.Component
            : names.All(actions.Contains) ? OuiPropKind.Action
            : OuiPropKind.Any;
    }

    /// <summary>A JSON value as an OpenUI value: numbers are doubles, arrays lists, objects <see cref="OuiObject"/>.</summary>
    public static object? FromJson(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => e.EnumerateArray().Select(FromJson).ToList(),
        JsonValueKind.Object => e.EnumerateObject().Aggregate(new OuiObject(), (o, p) => { o[p.Name] = FromJson(p.Value); return o; }),
        _ => null,
    };

    [GeneratedRegex(@"(\w+)\??\s*:\s*\$binding<")]
    private static partial Regex BindingProp();
}
