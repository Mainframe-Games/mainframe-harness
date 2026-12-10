using System.Globalization;
using System.Text;
using MainframeHarness.Core.Docs;

namespace MainframeHarness.Core.OpenUi;

/// <summary>An OpenUI block as RML, drawn with the harness library (docs/design/openui.md). Classes start
/// <c>oui-</c>; tables, code and markdown reuse the <c>md-</c> classes so they match the rest of the transcript.</summary>
public static class OpenUiRml
{
    /// <summary>The RML, and the interactive components in render order: a button's <c>data-arg</c> and an input's
    /// <c>data-oui</c> are <c>&lt;block key&gt;:&lt;index into Nodes&gt;</c>.</summary>
    public sealed record Rendered(string Rml, IReadOnlyList<OuiComponent> Nodes, OuiResult Result);

    /// <summary>Parses, evaluates and renders one block's program text. <paramref name="state"/> is the block's
    /// store, kept by the caller across renders; <paramref name="stale"/> draws every input and button disabled.</summary>
    public static Rendered RenderBlock(string source, string blockKey, bool stale, OuiObject? state = null)
    {
        var program = OuiProgram.Parse(source);
        var result = OuiEvaluator.Evaluate(program, OuiLibrary.Harness, state: state, placeholders: true);
        return Render(program, result, source, blockKey, stale);
    }

    public static Rendered Render(OuiProgram program, OuiResult result, string source, string blockKey, bool stale)
    {
        var w = new Writer(result.State, blockKey, stale);
        var sb = w.Sb;
        if (result.Root is null)
        {
            // Nothing renders (a fatal error): the source as a code block, the reason under it.
            sb.Append(MarkdownToRml.CodeBlock(source.Trim('\n'), "openui"));
            var fatal = result.Errors.FirstOrDefault(e => e.Severity is null) ?? new OuiError("parser", "parse-failed", null, null, null, "nothing to render");
            sb.Append($"<div class=\"oui-fail\">OpenUI {MarkdownToRml.Escape(fatal.Code)}: {MarkdownToRml.Escape(fatal.Message)}</div>\n");
            return new Rendered(sb.ToString(), w.Nodes, result);
        }
        sb.Append(stale ? "<div class=\"oui oui-stale\">\n" : "<div class=\"oui\">\n");
        if (program.Statements.Values.Any(s => s.Kind is OuiStatementKind.Query or OuiStatementKind.Mutation))
            sb.Append("<div class=\"oui-note\">Data queries are not supported here: showing their defaults.</div>\n");
        w.Node(result.Root);
        sb.Append("</div>\n");
        return new Rendered(sb.ToString(), w.Nodes, result);
    }

    private sealed class Writer(OuiObject state, string key, bool stale)
    {
        public StringBuilder Sb { get; } = new();
        public List<OuiComponent> Nodes { get; } = [];

        private static string E(string s) => MarkdownToRml.Escape(s);

        private static string? Str(OuiComponent c, string prop) => c.Props.GetValueOrDefault(prop) is { } v ? OuiJs.ToJsString(v) : null;

        // A bound prop shows the state value; any other prop its own.
        private object? Bound(OuiComponent c, string prop) =>
            c.Props.GetValueOrDefault(prop) is OuiBinding b ? state.GetValueOrDefault(b.Name) : c.Props.GetValueOrDefault(prop);

        private string Id(OuiComponent c)
        {
            Nodes.Add(c);
            return E(key + ":" + (Nodes.Count - 1).ToString(CultureInfo.InvariantCulture));
        }

        private string Disabled => stale ? " disabled=\"disabled\"" : "";

        public void Node(object? v)
        {
            switch (v)
            {
                case null:
                    return;
                case OuiComponent c:
                    Component(c);
                    return;
                case List<object?> list:
                    foreach (var x in list)
                        Node(x);
                    return;
                case string or double or bool:
                    Sb.Append($"<div class=\"oui-plain\">{E(OuiJs.ToJsString(v))}</div>\n");
                    return;
            }
        }

        private void Children(OuiComponent c, string prop) => Node(c.Props.GetValueOrDefault(prop));

        private void Component(OuiComponent c)
        {
            switch (c.Type)
            {
                case "Stack":
                    Sb.Append($"<div class=\"oui-stack oui-gap-{E(Str(c, "gap") ?? "medium")}\">\n");
                    Children(c, "children");
                    Sb.Append("</div>\n");
                    break;
                case "Row":
                    Sb.Append($"<div class=\"oui-row oui-align-{E(Str(c, "align") ?? "start")}\">\n");
                    Children(c, "children");
                    Sb.Append("</div>\n");
                    break;
                case "Card":
                    Sb.Append("<div class=\"oui-card\">\n");
                    if (Str(c, "title") is { Length: > 0 } title)
                        Sb.Append($"<div class=\"oui-card-title\">{E(title)}</div>\n");
                    Children(c, "children");
                    Sb.Append("</div>\n");
                    break;
                case "Separator":
                    Sb.Append("<div class=\"md-hr\"></div>\n");
                    break;
                case "Header":
                    Sb.Append($"<div class=\"oui-header\"><div class=\"oui-title\">{E(Str(c, "title") ?? "")}</div>");
                    if (Str(c, "subtitle") is { Length: > 0 } sub)
                        Sb.Append($"<div class=\"oui-subtitle\">{E(sub)}</div>");
                    Sb.Append("</div>\n");
                    break;
                case "Text":
                    Sb.Append($"<div class=\"oui-text oui-text-{E(Str(c, "variant") ?? "body")}\">{MarkdownToRml.Convert(Str(c, "text") ?? "")}</div>\n");
                    break;
                case "Code":
                    Sb.Append(MarkdownToRml.CodeBlock(Str(c, "code") ?? "", Str(c, "language")));
                    break;
                case "Callout":
                    Sb.Append($"<div class=\"oui-callout oui-{E(Str(c, "kind") ?? "info")}\">");
                    if (Str(c, "title") is { Length: > 0 } ct)
                        Sb.Append($"<div class=\"oui-callout-title\">{E(ct)}</div>");
                    Sb.Append(MarkdownToRml.Convert(Str(c, "text") ?? "")).Append("</div>\n");
                    break;
                case "Tag":
                    Sb.Append($"<span class=\"oui-tag oui-tag-{E(Str(c, "color") ?? "gray")}\">{E(Str(c, "text") ?? "")}</span>");
                    break;
                case "Table":
                    Table(c);
                    break;
                case "List":
                    var ordered = c.Props.GetValueOrDefault("ordered") is true;
                    var n = 0;
                    Sb.Append("<div class=\"oui-list\">\n");
                    foreach (var item in c.Props.GetValueOrDefault("items") as List<object?> ?? [])
                    {
                        n++;
                        var bullet = ordered ? n.ToString(CultureInfo.InvariantCulture) + "." : "&#8226;";
                        Sb.Append($"<div class=\"md-li\"><span class=\"md-bullet\">{bullet}</span> <span class=\"md-li-text\">");
                        if (item is OuiComponent ic)
                            Component(ic);
                        else
                            Sb.Append(Inline(item));
                        Sb.Append("</span></div>\n");
                    }
                    Sb.Append("</div>\n");
                    break;
                case "Progress":
                    var pct = Math.Clamp(OuiJs.ToNumber(c.Props.GetValueOrDefault("value")), 0, 100);
                    var pctText = OuiJs.NumberToString(Math.Round(pct));
                    Sb.Append("<div class=\"oui-progress\"><div class=\"oui-progress-label\">");
                    Sb.Append($"<span>{E(Str(c, "label") ?? "")}</span><span class=\"oui-progress-value\">{pctText}%</span></div>");
                    Sb.Append($"<div class=\"oui-bar\"><div class=\"oui-fill\" style=\"width: {pctText}%;\"></div></div></div>\n");
                    break;
                case "Button":
                    var variant = Str(c, "variant") switch { "primary" => " primary", "danger" => " danger", _ => "" };
                    var label = E(Str(c, "label") ?? "");
                    Sb.Append(stale
                        ? $"<span class=\"btn oui-btn disabled{variant}\">{label}</span>"
                        : $"<span class=\"btn oui-btn{variant}\" data-action=\"oui\" data-arg=\"{Id(c)}\">{label}</span>");
                    break;
                case "TextInput":
                    var placeholder = Str(c, "placeholder") is { } ph ? $" placeholder=\"{E(ph)}\"" : "";
                    Sb.Append($"<input type=\"text\" class=\"text oui-input\" data-oui=\"{Id(c)}\" value=\"{E(OuiJs.ToJsString(Bound(c, "value")))}\"{placeholder}{Disabled}/>\n");
                    break;
                case "Select":
                    var selected = OuiJs.ToJsString(Bound(c, "value"));
                    Sb.Append($"<select class=\"oui-select\" data-oui=\"{Id(c)}\"{Disabled}>");
                    foreach (var o in c.Props.GetValueOrDefault("options") as List<object?> ?? [])
                    {
                        var text = E(OuiJs.ToJsString(o));
                        Sb.Append($"<option value=\"{text}\"{(OuiJs.ToJsString(o) == selected ? " selected=\"selected\"" : "")}>{text}</option>");
                    }
                    Sb.Append("</select>\n");
                    break;
                case "Checkbox":
                    var check = OuiJs.Truthy(Bound(c, "value")) ? " checked=\"checked\"" : "";
                    Sb.Append($"<div class=\"oui-check\"><input type=\"checkbox\" class=\"checkbox\" data-oui=\"{Id(c)}\"{check}{Disabled}/>");
                    Sb.Append($"<span>{E(Str(c, "label") ?? "")}</span></div>\n");
                    break;
                case OuiEvaluator.UnknownType:
                    Sb.Append($"<span class=\"chip oui-unknown\">unknown: {E(Str(c, "name") ?? "")}</span>");
                    break;
                case OuiEvaluator.UnsupportedType:
                    Sb.Append($"<div class=\"oui-note\">{E(Str(c, "name") ?? "")} is not supported here.</div>\n");
                    break;
            }
        }

        private void Table(OuiComponent c)
        {
            Sb.Append("<table class=\"md-table oui-table\">\n<thead><tr>");
            var columns = c.Props.GetValueOrDefault("columns") as List<object?> ?? [];
            foreach (var h in columns)
                Sb.Append($"<td class=\"md-th\">{E(OuiJs.ToJsString(h))}</td>");
            Sb.Append("</tr></thead>\n<tbody>\n");
            foreach (var row in c.Props.GetValueOrDefault("rows") as List<object?> ?? [])
            {
                var cells = row as List<object?> ?? [row];
                Sb.Append("<tr>");
                for (var k = 0; k < Math.Max(columns.Count, cells.Count); k++)
                {
                    Sb.Append("<td>");
                    if (k < cells.Count && cells[k] is OuiComponent cell)
                        Component(cell);
                    else if (k < cells.Count)
                        Sb.Append(Inline(cells[k]));
                    Sb.Append("</td>");
                }
                Sb.Append("</tr>\n");
            }
            Sb.Append("</tbody>\n</table>\n");
        }

        // A value inside a cell or list item: text with markdown's inline styles, without a paragraph around it.
        private static string Inline(object? v)
        {
            var rml = MarkdownToRml.Convert(OuiJs.ToJsString(v)).Trim();
            const string open = "<p class=\"md-p\">", close = "</p>";
            return rml.StartsWith(open, StringComparison.Ordinal) && rml.EndsWith(close, StringComparison.Ordinal)
                && rml.IndexOf(open, open.Length, StringComparison.Ordinal) < 0
                ? rml[open.Length..^close.Length]
                : rml;
        }
    }
}
