using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MainframeHarness.Core.OpenUi;

/// <summary>An event a block sends to its host (language.md §6.3): <c>continue_conversation</c>, <c>open_url</c>,
/// or a custom action's name.</summary>
public sealed record OuiEvent(string Type, string HumanFriendlyMessage, OuiObject Params, string? FormName, OuiObject FormState)
{
    /// <summary>The text that goes to the session for a <c>continue_conversation</c>: the message, then the context
    /// and each form value on its own <c>name: value</c> line.</summary>
    public string ToMessage()
    {
        var sb = new StringBuilder(HumanFriendlyMessage);
        if (Params.TryGetValue("context", out var context))
            sb.Append("\ncontext: ").Append(Text(context));
        foreach (var (name, value) in Flatten(FormState))
            sb.Append('\n').Append(name).Append(": ").Append(Text(value));
        return sb.ToString();
    }

    // Page $variables are plain values; fields are { value, componentType }; a form nests its fields one level.
    private static IEnumerable<(string, object?)> Flatten(OuiObject state)
    {
        foreach (var (key, value) in state)
        {
            if (value is OuiObject field && field.ContainsKey("componentType"))
                yield return (key, field.GetValueOrDefault("value"));
            else if (value is OuiObject form && !key.StartsWith('$'))
                foreach (var inner in Flatten(form))
                    yield return inner;
            else
                yield return (key.TrimStart('$'), value);
        }
    }

    private static string Text(object? v) => v switch
    {
        string s => s,
        double or bool or null => OuiJs.ToJsString(v ?? "null"),
        _ => JsonSerializer.Serialize(Plain(v), OuiEventJson.Default.Object),
    };

    private static object? Plain(object? v) => v switch
    {
        List<object?> l => l.Select(Plain).ToList(),
        OuiObject o => o.ToDictionary(p => p.Key, p => Plain(p.Value)),
        OuiComponent c => c.Type,
        OuiAction or OuiBinding => null,
        _ => v,
    };

    /// <summary>The URL of an <c>open_url</c> event when it is http or https; anything else is not opened.</summary>
    public Uri? OpenableUrl =>
        Params.GetValueOrDefault("url") is string s && Uri.TryCreate(s, UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) ? u : null;
}

/// <summary>One rendered block: its program, its state store, its form fields, and the actions its buttons run.
/// The host keeps it across renders so user input survives.</summary>
public sealed class OuiInstance
{
    private readonly OuiLibrary _lib;
    private OuiProgram _program;
    private OuiObject _defaults;
    // Fields written by inputs, by form name ("" = page level), then field name: { value, componentType }.
    private readonly Dictionary<string, OuiObject> _fields = new(StringComparer.Ordinal);

    public OuiInstance(string source, OuiLibrary? library = null)
    {
        _lib = library ?? OuiLibrary.Harness;
        Source = source;
        _program = OuiProgram.Parse(source);
        _defaults = Defaults(_program);
    }

    public string Source { get; private set; }
    public OuiObject State { get; } = new();

    /// <summary>The last render's interactive components, indexed as their RML ids are.</summary>
    public IReadOnlyList<OuiComponent> Nodes { get; private set; } = [];

    /// <summary>A new text for the block (the reply grew): parsed again, user state kept (§5.1).</summary>
    public void Update(string source)
    {
        if (source == Source)
            return;
        Source = source;
        _program = OuiProgram.Parse(source);
        _defaults = Defaults(_program);
    }

    private OuiObject Defaults(OuiProgram program)
    {
        var d = new OuiObject();
        OuiEvaluator.Evaluate(program, _lib, state: d);
        return d;
    }

    public OuiResult Evaluate() => OuiEvaluator.Evaluate(_program, _lib, state: State, placeholders: true);

    public string Render(string blockKey, bool stale)
    {
        var r = OpenUiRml.Render(_program, Evaluate(), Source, blockKey, stale);
        Nodes = r.Nodes;
        return r.Rml;
    }

    /// <summary>The user changed an input: a bound <c>$variable</c> takes the value, and the field is recorded under
    /// its form for the events (§5.2, §5.3). False when nothing changed (RmlUi reports a select's first value too).</summary>
    public bool Input(OuiComponent node, object? value)
    {
        var changed = false;
        if (node.Props.GetValueOrDefault("value") is OuiBinding b && !(State.TryGetValue(b.Name, out var old) && Equals(old, value)))
        {
            State[b.Name] = value;
            changed = true;
        }
        if (node.Props.GetValueOrDefault("name") is string name)
        {
            var form = FormOf(node) ?? "";
            if (!_fields.TryGetValue(form, out var fields))
                _fields[form] = fields = new OuiObject();
            if (!(fields.GetValueOrDefault(name) is OuiObject f && Equals(f.GetValueOrDefault("value"), value)))
            {
                fields[name] = new OuiObject { ["value"] = value, ["componentType"] = ComponentType(node.Type) };
                changed = true;
            }
        }
        return changed;
    }

    private static string ComponentType(string type) => type switch
    {
        "TextInput" or "Input" => "input",
        _ => type.ToLowerInvariant(),
    };

    /// <summary>A button was clicked: its action runs in order (§6.3) and the host events come back. A button with
    /// no action sends its label.</summary>
    public List<OuiEvent> Click(OuiComponent node)
    {
        var events = new List<OuiEvent>();
        var form = FormOf(node);
        var action = node.Props.GetValueOrDefault("action");
        IEnumerable<OuiActionStep> steps = action switch
        {
            OuiAction a => a.Steps,
            List<object?> list => list.OfType<OuiAction>().SelectMany(a => a.Steps),
            _ => [new OuiActionStep("ToAssistant", [node.Props.GetValueOrDefault("label")])],
        };
        foreach (var step in steps)
        {
            switch (step.Name)
            {
                case "Set":
                    if (step.Args[0] is string target)
                        State[target] = step.Deferred is { } expr
                            ? OuiEvaluator.EvaluateExpression(_program, _lib, State, expr, step.Scope)
                            : step.Args[1];
                    break;
                case "Reset":
                    foreach (var name in step.Args.OfType<string>())
                        State[name] = _defaults.GetValueOrDefault(name);
                    break;
                case "Run":
                    // No tools here: running a mutation fails (tool-not-found), which stops the rest (§6.3);
                    // fetching a query again never does.
                    if (step.Args[0] is string id && _program.Statements.GetValueOrDefault(id)?.Kind == OuiStatementKind.Mutation)
                        return events;
                    break;
                case "ToAssistant":
                    var p = new OuiObject();
                    if (step.Args.Count > 1)
                        p["context"] = step.Args[1];
                    events.Add(new OuiEvent("continue_conversation", OuiJs.ToJsString(step.Args[0]), p, form, FormState(form)));
                    break;
                case "OpenUrl":
                    events.Add(new OuiEvent("open_url", "", new OuiObject { ["url"] = step.Args[0] }, form, FormState(form)));
                    break;
                default:
                    if (!step.Valid || !_lib.Actions.TryGetValue(step.Name, out var def))
                        break;
                    var named = new OuiObject();
                    for (var i = 0; i < def.Params.Count && i < step.Args.Count; i++)
                        named[def.Params[i].Name] = step.Args[i];
                    events.Add(new OuiEvent(step.Name, "", named, form, FormState(form)));
                    break;
            }
        }
        return events;
    }

    // Inside a form: that form's fields. Outside: the page's $variables as plain values, and the page-level fields.
    private OuiObject FormState(string? form)
    {
        var s = new OuiObject();
        if (form is not null)
        {
            s[form] = _fields.TryGetValue(form, out var f) ? Copy(f) : new OuiObject();
            return s;
        }
        foreach (var (k, v) in State)
            s[k] = v;
        if (_fields.TryGetValue("", out var page))
            foreach (var (k, v) in page)
                s[k] = v;
        return s;
    }

    private static OuiObject Copy(OuiObject o) => o.Aggregate(new OuiObject(), (n, p) => { n[p.Key] = p.Value; return n; });

    // The name of the nearest enclosing form component (one that gives a form name to its subtree, §5.3).
    private string? FormOf(OuiComponent node)
    {
        string? found = null;
        Walk(Evaluate().Root, null);
        return found;

        bool Walk(object? v, string? form)
        {
            switch (v)
            {
                case OuiComponent c:
                    if (Same(c, node))
                    {
                        found = form;
                        return true;
                    }
                    var inner = c.Type == "Form" && c.Props.GetValueOrDefault("name") is string n ? n : form;
                    return c.Props.Values.Any(x => Walk(x, inner));
                case List<object?> list:
                    return list.Any(x => Walk(x, form));
            }
            return false;
        }
    }

    // A node from an earlier evaluation and its copy in this one: same type, statement and props.
    private static bool Same(OuiComponent a, OuiComponent b) =>
        ReferenceEquals(a, b) || (a.Type == b.Type && a.Statement == b.Statement && a.Props.Count == b.Props.Count
            && a.Props.All(p => b.Props.TryGetValue(p.Key, out var o) && Equals(Key(p.Value), Key(o))));

    private static object? Key(object? v) => v switch
    {
        OuiBinding or string or double or bool or null => v,
        OuiComponent c => c.Type + c.Statement,
        _ => v.GetType().Name,
    };

    /// <summary>A short label for status lines: "TextInput branch".</summary>
    public static string Describe(OuiComponent c) =>
        c.Type + (c.Props.GetValueOrDefault("name") is string n ? " " + n : c.Props.GetValueOrDefault("label") is string l ? " " + l : "");

    internal static string Index(int i) => i.ToString(CultureInfo.InvariantCulture);
}

[System.Text.Json.Serialization.JsonSerializable(typeof(object))]
[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, object?>))]
[System.Text.Json.Serialization.JsonSerializable(typeof(List<object?>))]
[System.Text.Json.Serialization.JsonSerializable(typeof(double))]
[System.Text.Json.Serialization.JsonSerializable(typeof(bool))]
internal sealed partial class OuiEventJson : System.Text.Json.Serialization.JsonSerializerContext;

/// <summary>Where a block's events go in the harness (docs/design/openui.md).</summary>
public static class OuiHost
{
    /// <summary>A <c>continue_conversation</c> goes through <see cref="Claude.ClaudeSession.Send"/>, which queues it
    /// mid-turn like a typed message; the http and https URLs come back for the caller to open; anything else does
    /// nothing here.</summary>
    public static List<Uri> Deliver(Claude.ClaudeSession session, IEnumerable<OuiEvent> events)
    {
        var open = new List<Uri>();
        foreach (var e in events)
        {
            if (e.Type == "continue_conversation")
                session.Send(e.ToMessage());
            else if (e.Type == "open_url" && e.OpenableUrl is { } url)
                open.Add(url);
        }
        return open;
    }
}
