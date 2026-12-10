using System.Globalization;

namespace MainframeHarness.Core.OpenUi;

/// <summary>An error in the shape of language.md §8.3. <see cref="Severity"/> is "warning" for the non-fatal
/// <c>no-root</c>.</summary>
public sealed record OuiError(string Source, string Code, string? StatementId, string? Component, string? Path, string Message)
{
    public string? Severity { get; init; }
}

/// <summary>What a program renders: the entry's component tree, the errors, unresolved and orphan names, and the
/// state store.</summary>
public sealed class OuiResult
{
    public OuiComponent? Root { get; init; }
    public required List<OuiError> Errors { get; init; }
    public required HashSet<string> Unresolved { get; init; }
    public required HashSet<string> Orphans { get; init; }
    public bool Incomplete { get; init; }
    public required OuiObject State { get; init; }

    /// <summary>A fatal error: nothing renders.</summary>
    public bool Fatal => Root is null && Errors.Any(e => e.Severity is null && e.Code is "no-root" or "parse-failed" or "parse-exception");
}

/// <summary>Evaluates a program against a library (language.md §2-3, §6.3, §8).</summary>
public sealed class OuiEvaluator
{
    // A value that is left out: an unresolved reference, a dropped component, an inline Query. Array literals and
    // component props skip it; operators read it as null.
    private static readonly object Omit = new();

    /// <summary>The placeholder type of an unknown component; its <c>name</c> prop holds the name written.</summary>
    public const string UnknownType = "!Unknown";

    /// <summary>The placeholder type of an inline <c>Query</c> or <c>Mutation</c>.</summary>
    public const string UnsupportedType = "!Unsupported";

    private static readonly IReadOnlyDictionary<string, object?> NoScope = new Dictionary<string, object?>();

    private readonly OuiProgram _program;
    private readonly OuiLibrary _lib;
    private readonly bool _streaming;
    private readonly bool _placeholders;
    private readonly OuiObject _state;
    private readonly IReadOnlyDictionary<string, object?> _queryResults;
    private readonly List<OuiError> _errors = [];
    private readonly HashSet<(string, string?, string?, string?)> _errorKeys = [];
    private readonly HashSet<string> _unresolved = new(StringComparer.Ordinal);
    private readonly List<string> _stack = [];
    private string? _statement;
    private bool _inStateDefault;

    private OuiEvaluator(OuiProgram program, OuiLibrary lib, bool streaming, OuiObject state, IReadOnlyDictionary<string, object?>? queryResults,
        bool placeholders)
    {
        _placeholders = placeholders;
        _program = program;
        _lib = lib;
        _streaming = streaming;
        _state = state;
        _queryResults = queryResults ?? NoScope;
    }

    /// <summary>Evaluates <paramref name="program"/>. <paramref name="state"/> is the store to use (and fill with
    /// defaults for names it does not hold yet); <paramref name="queryResults"/> holds query results by statement
    /// name (a query without one reads its defaults). With <paramref name="placeholders"/>, an unknown component or
    /// an inline <c>Query</c>/<c>Mutation</c> stays in the tree as <see cref="UnknownType"/> /
    /// <see cref="UnsupportedType"/> so the host can show a diagnostic (§10) instead of blank space.</summary>
    public static OuiResult Evaluate(OuiProgram program, OuiLibrary library, bool streaming = false, OuiObject? state = null,
        IReadOnlyDictionary<string, object?>? queryResults = null, bool placeholders = false)
    {
        var e = new OuiEvaluator(program, library, streaming, state ?? new OuiObject(), queryResults, placeholders);
        return e.Run();
    }

    private OuiResult Run()
    {
        InitState();
        var statements = _program.Statements;
        OuiComponent? root = null;
        string? entry = null;
        if (statements.TryGetValue("root", out var rootSt))
        {
            entry = "root";
            if (EvalStatement(rootSt) is OuiComponent c)
                root = c;
            else if (!_streaming)
                Error("runtime", "no-root", null, null, null, "root does not evaluate to a component");
        }
        else if (_lib.Root is { } rootType
                 && statements.Values.FirstOrDefault(s => s.Kind == OuiStatementKind.Value && s.Expr is OuiCall { IsFunction: false } call && call.Name == rootType) is { } fallback)
        {
            entry = fallback.Name;
            root = EvalStatement(fallback) as OuiComponent;
            if (!_streaming)
                Error("parser", "no-root", null, null, null, $"no root statement; rendering {fallback.Name}", "warning");
        }
        else if (!_streaming && statements.Count > 0)
            Error("parser", "no-root", null, null, null, "no root statement and no statement calls the root component");
        if (!_streaming && statements.Count == 0 && _program.HasText)
            Error("parser", "parse-failed", null, null, null, "the response has text but no statements");
        return new OuiResult
        {
            Root = root,
            Errors = _errors,
            Unresolved = _unresolved,
            Orphans = entry is null ? [] : Orphans(entry),
            Incomplete = _program.Incomplete,
            State = _state,
        };
    }

    // §5.1: declared defaults in program order (a later state reads as null), then every other $name as null.
    // Defaults apply only to names the store does not hold yet.
    private void InitState()
    {
        foreach (var s in _program.Statements.Values.Where(s => s.Kind == OuiStatementKind.State))
        {
            if (_state.ContainsKey(s.Name))
                continue;
            _inStateDefault = true;
            _statement = s.Name;
            _state[s.Name] = Value(Eval(s.Expr, false, NoScope));
            _inStateDefault = false;
        }
        foreach (var s in _program.Statements.Values)
            foreach (var name in Walk(s.Expr).OfType<OuiStateRef>().Select(r => r.Name))
                _state.TryAdd(name, null);
    }

    private HashSet<string> Orphans(string entry)
    {
        var statements = _program.Statements;
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>(statements.Values
            .Where(s => s.Kind is OuiStatementKind.Query or OuiStatementKind.Mutation).Select(s => s.Name).Append(entry));
        while (queue.TryDequeue(out var name))
        {
            if (!reached.Add(name) || !statements.TryGetValue(name, out var st))
                continue;
            foreach (var r in References(st.Expr))
                queue.Enqueue(r);
        }
        return statements.Values.Where(s => s.Kind == OuiStatementKind.Value && !reached.Contains(s.Name))
            .Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The statement names an expression references; an <c>@Each</c> loop variable shadows a statement of
    /// the same name inside its template.</summary>
    internal static IEnumerable<string> References(OuiExpr e, IReadOnlySet<string>? bound = null)
    {
        bound ??= new HashSet<string>();
        if (e is OuiRef r)
        {
            if (!bound.Contains(r.Name))
                yield return r.Name;
            yield break;
        }
        if (e is OuiCall { IsFunction: true, Name: "Each", Args.Count: >= 3 } each && each.Args[1] is OuiLiteral { Value: string loopVar })
        {
            foreach (var x in References(each.Args[0], bound).Concat(References(each.Args[1], bound)))
                yield return x;
            foreach (var x in References(each.Args[2], new HashSet<string>(bound) { loopVar }))
                yield return x;
            yield break;
        }
        foreach (var child in Children(e))
            foreach (var x in References(child, bound))
                yield return x;
    }

    internal static IEnumerable<OuiExpr> Walk(OuiExpr e) => Children(e).SelectMany(Walk).Prepend(e);

    private static IEnumerable<OuiExpr> Children(OuiExpr e) => e switch
    {
        OuiArrayExpr a => a.Items,
        OuiObjectExpr o => o.Entries.Select(x => x.Value),
        OuiCall c => c.Args,
        OuiMember m => [m.Target],
        OuiIndex i => [i.Target, i.Index],
        OuiUnary u => [u.Operand],
        OuiBinary b => [b.Left, b.Right],
        OuiTernary t => [t.Condition, t.Then, t.Else],
        OuiAssign a => [a.Value],
        _ => [],
    };

    private void Error(string source, string code, string? statementId, string? component, string? path, string message, string? severity = null)
    {
        if (_errorKeys.Add((code, statementId, component, path)))
            _errors.Add(new OuiError(source, code, statementId, component, path, message) { Severity = severity });
    }

    private void Error(string code, string? component, string? path, string message) =>
        Error(code == "runtime-error" ? "runtime" : "parser", code, _statement, component, path, message);

    private static object? Value(object? v) => ReferenceEquals(v, Omit) ? null : v;

    // shortcut: a statement is evaluated again at every reference (the spec copies the tree per reference); a
    // program that references one statement from many places pays for each, which is fine at reply sizes.
    private object? EvalStatement(OuiStatement st)
    {
        if (_stack.Contains(st.Name))
        {
            _unresolved.Add(st.Name);
            return Omit;
        }
        var saved = _statement;
        _stack.Add(st.Name);
        _statement = st.Name;
        try
        {
            return st.Kind switch
            {
                OuiStatementKind.Query => _queryResults.TryGetValue(st.Name, out var r) ? r
                    : st.Expr is OuiCall { Args.Count: >= 3 } q ? Value(Eval(q.Args[2], false, NoScope)) : null,
                OuiStatementKind.Mutation => _queryResults.TryGetValue(st.Name, out var m) ? m
                    : new OuiObject { ["status"] = "idle", ["data"] = null, ["error"] = null },
                _ => Eval(st.Expr, true, NoScope) is var v && v is OuiComponent { Statement: null } c ? Named(c, st.Name) : v,
            };
        }
        finally
        {
            _stack.RemoveAt(_stack.Count - 1);
            _statement = saved;
        }
    }

    /// <summary>Evaluates an expression. <paramref name="valuePosition"/>: a direct argument of a component call or
    /// element of an array literal (§2.1), where <c>Query</c>/<c>Mutation</c> report <c>inline-reserved</c>.</summary>
    private object? Eval(OuiExpr e, bool valuePosition, IReadOnlyDictionary<string, object?> scope)
    {
        switch (e)
        {
            case OuiLiteral l:
                return l.Value;
            case OuiRef r:
                if (scope.TryGetValue(r.Name, out var loopValue))
                    return loopValue;
                if (_program.Statements.TryGetValue(r.Name, out var st) && st.Kind != OuiStatementKind.State)
                    return EvalStatement(st);
                _unresolved.Add(r.Name);
                return Omit;
            case OuiStateRef s:
                return _state.GetValueOrDefault(s.Name);
            case OuiAssign a:
                Eval(a.Value, false, scope);
                return _state.GetValueOrDefault(a.Name);
            case OuiArrayExpr arr:
                var list = new List<object?>(arr.Items.Count);
                foreach (var item in arr.Items)
                    if (Eval(item, true, scope) is var v && !ReferenceEquals(v, Omit))
                        list.Add(v);
                return list;
            case OuiObjectExpr obj:
                var o = new OuiObject();
                foreach (var (key, valueExpr) in obj.Entries)
                    o[key] = Value(Eval(valueExpr, false, scope));
                return o;
            case OuiMember m:
                return Member(Value(Eval(m.Target, false, scope)), m.Field);
            case OuiIndex ix:
                return Index(Value(Eval(ix.Target, false, scope)), Value(Eval(ix.Index, false, scope)));
            case OuiUnary u:
                var operand = Value(Eval(u.Operand, false, scope));
                return u.Op == "!" ? !OuiJs.Truthy(operand) : Num(-OuiJs.ToNumber(operand));
            case OuiBinary b:
                return Binary(b, scope);
            case OuiTernary t:
                return Eval(OuiJs.Truthy(Value(Eval(t.Condition, false, scope))) ? t.Then : t.Else, valuePosition, scope);
            case OuiCall c when c.IsFunction:
                return Function(c, scope);
            case OuiCall c:
                return ComponentCall(c, valuePosition, scope);
        }
        return null;
    }

    private static double Num(double d) => double.IsNaN(d) ? 0 : d == 0 ? 0 : d; // no NaN, no -0

    private object? Binary(OuiBinary b, IReadOnlyDictionary<string, object?> scope)
    {
        var left = Value(Eval(b.Left, false, scope));
        switch (b.Op)
        {
            case "&&": return OuiJs.Truthy(left) ? Value(Eval(b.Right, false, scope)) : left;
            case "||": return OuiJs.Truthy(left) ? left : Value(Eval(b.Right, false, scope));
        }
        var right = Value(Eval(b.Right, false, scope));
        double x = OuiJs.ToNumber(left), y = OuiJs.ToNumber(right);
        return b.Op switch
        {
            "+" when left is string || right is string => OuiJs.ToJsString(left) + OuiJs.ToJsString(right),
            "+" => Num(x + y),
            "-" => Num(x - y),
            "*" => Num(x * y),
            "/" => y == 0 ? 0.0 : Num(x / y),
            "%" => y == 0 ? 0.0 : Num(x % y),
            "==" => OuiJs.LooseEquals(left, right),
            "!=" => !OuiJs.LooseEquals(left, right),
            ">" => x > y,
            "<" => x < y,
            ">=" => x >= y,
            "<=" => x <= y,
            _ => null,
        };
    }

    // §3.3: a field of an object; on an array "length" or a pluck of the field from every element.
    private static object? Member(object? target, string field) => target switch
    {
        OuiObject o => o.GetValueOrDefault(field),
        List<object?> a when field == "length" => (double)a.Count,
        List<object?> a => a.Select(x => Property(x, field)).ToList(),
        _ => null,
    };

    // A JavaScript property read on one element: an object's key, or an array's index written as a string.
    private static object? Property(object? target, string key) => target switch
    {
        OuiObject o => o.GetValueOrDefault(key),
        List<object?> a when int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < a.Count
            && i.ToString(CultureInfo.InvariantCulture) == key => a[i],
        _ => null,
    };

    private static object? Index(object? target, object? index) => (target, index) switch
    {
        (_, null) => null,
        (List<object?> a, double d) when d >= 0 && d < a.Count && d == Math.Floor(d) => a[(int)d],
        (List<object?> a, string s) => Property(a, s),
        (OuiObject o, _) => o.GetValueOrDefault(OuiJs.ToJsString(index)),
        _ => null,
    };

    private object? ComponentCall(OuiCall c, bool valuePosition, IReadOnlyDictionary<string, object?> scope)
    {
        switch (c.Name)
        {
            case "Query" or "Mutation":
                if (valuePosition)
                    Error("inline-reserved", c.Name, null, $"{c.Name} is only valid as the whole right side of a statement");
                return _placeholders ? Placeholder(UnsupportedType, c.Name) : Omit;
            case "Action":
                return ActionGroup(c, scope);
        }
        if (!_lib.Components.TryGetValue(c.Name, out var def))
        {
            Error("unknown-component", c.Name, null, $"unknown component {c.Name}; available: {string.Join(", ", _lib.Components.Keys)}");
            return _placeholders ? Placeholder(UnknownType, c.Name) : Omit;
        }
        var comp = new OuiComponent(c.Name);
        var dropped = false;
        for (var i = 0; i < def.Props.Count; i++)
        {
            var prop = def.Props[i];
            var path = "/" + prop.Name;
            object? value;
            var unresolvedArg = false;
            if (i >= c.Args.Count)
                value = Omit;
            else if (prop.Bindable && c.Args[i] is OuiStateRef bound)
                value = new OuiBinding(bound.Name);
            else
            {
                value = Eval(c.Args[i], true, scope);
                unresolvedArg = ReferenceEquals(value, Omit) && c.Args[i] is OuiRef;
            }
            var missing = ReferenceEquals(value, Omit);
            if (missing || value is null)
            {
                if (prop.HasDefault)
                    comp.Props[prop.Name] = prop.Default;
                else if (prop.Required)
                {
                    if (!(unresolvedArg && _streaming))
                        Error(missing ? "missing-required" : "null-required",
                            c.Name, path, $"{(value is null ? "null" : "missing")} required field \"{path}\"");
                    dropped = true;
                }
                continue;
            }
            if (Check(prop, value, c.Name, path) is { } ok)
                comp.Props[prop.Name] = ok;
            else if (prop.HasDefault)
                comp.Props[prop.Name] = prop.Default;
            else if (prop.Required)
                dropped = true;
        }
        if (c.Args.Count > def.Props.Count)
            Error("excess-args", c.Name, null, $"{c.Name} takes {def.Props.Count} arguments, got {c.Args.Count}");
        return dropped ? Omit : comp;
    }

    // A value checked against a prop's schema (§8.2, §8.4): the value to keep, or null after a type-mismatch.
    private object? Check(OuiPropDef prop, object value, string? component, string path)
    {
        if (value is OuiBinding)
            return value;
        var ok = prop.Kind switch
        {
            OuiPropKind.String => value is string s && (prop.Enum is null || _streaming || prop.Enum.Contains(s)),
            OuiPropKind.Number => value is double,
            OuiPropKind.Boolean => value is bool,
            OuiPropKind.Object => value is OuiObject,
            OuiPropKind.Array => value is List<object?>,
            OuiPropKind.Component => value is OuiComponent,
            OuiPropKind.Action => value is OuiAction or List<object?>, // a plain list of actions is data (§6.3)
            OuiPropKind.ComponentList => value is List<object?>,
            _ => true,
        };
        if (!ok)
        {
            Error("type-mismatch", component, path, $"\"{path}\" does not match {prop.Kind}");
            return null;
        }
        if (prop.Kind != OuiPropKind.ComponentList)
            return value;
        // A slot that takes only components: data is a type-mismatch and left out; explicit nulls are kept.
        var items = (List<object?>)value;
        var kept = new List<object?>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is null or OuiComponent)
                kept.Add(items[i]);
            else
                Error("type-mismatch", component, $"{path}/{i}", $"\"{path}/{i}\" takes a component");
        }
        return kept;
    }

    private static OuiComponent Named(OuiComponent c, string statement)
    {
        c.Statement = statement;
        return c;
    }

    /// <summary>Evaluates one expression against the current state, as an action does when it runs (§6.3).</summary>
    internal static object? EvaluateExpression(OuiProgram program, OuiLibrary library, OuiObject state, OuiExpr expr,
        IReadOnlyDictionary<string, object?>? scope)
    {
        var e = new OuiEvaluator(program, library, false, state, null, false);
        return Value(e.Eval(expr, false, scope ?? NoScope));
    }

    private static OuiComponent Placeholder(string type, string name)
    {
        var p = new OuiComponent(type);
        p.Props["name"] = name;
        return p;
    }

    private OuiAction ActionGroup(OuiCall c, IReadOnlyDictionary<string, object?> scope)
    {
        var steps = new List<OuiActionStep>();
        if (c.Args.Count > 0 && Value(Eval(c.Args[0], false, scope)) is List<object?> items)
            foreach (var a in items.OfType<OuiAction>())
                steps.AddRange(a.Steps);
        return new OuiAction(steps);
    }

    private object? Function(OuiCall c, IReadOnlyDictionary<string, object?> scope)
    {
        object? Arg(int i) => i < c.Args.Count ? Value(Eval(c.Args[i], false, scope)) : null;
        switch (c.Name)
        {
            case "Count": return Arg(0) is List<object?> l ? (double)l.Count : 0.0;
            case "First": return Arg(0) is List<object?> { Count: > 0 } f ? f[0] : null;
            case "Last": return Arg(0) is List<object?> { Count: > 0 } la ? la[^1] : null;
            case "Sum": return Arg(0) is List<object?> s ? Num(s.Sum(OuiJs.ToNumber)) : 0.0;
            case "Avg": return Arg(0) is List<object?> { Count: > 0 } av ? Num(av.Average(OuiJs.ToNumber)) : 0.0;
            case "Min": return Arg(0) is List<object?> { Count: > 0 } mi ? mi.Min(OuiJs.ToNumber) : 0.0;
            case "Max": return Arg(0) is List<object?> { Count: > 0 } ma ? ma.Max(OuiJs.ToNumber) : 0.0;
            case "Filter": return OuiBuiltins.Filter(Arg(0), OuiJs.ToJsString(Arg(1)), c.Args.Count > 2 ? Arg(2) : "==", Arg(3));
            case "Sort": return OuiBuiltins.Sort(Arg(0), OuiJs.ToJsString(Arg(1)), Arg(2) as string == "desc");
            case "Round":
                var places = OuiJs.ToNumber(Arg(1));
                var f10 = Math.Pow(10, places);
                return OuiBuiltins.Map(Arg(0), n => Num(Math.Floor(n * f10 + 0.5) / f10));
            case "Abs": return OuiBuiltins.Map(Arg(0), Math.Abs);
            case "Floor": return OuiBuiltins.Map(Arg(0), Math.Floor);
            case "Ceil": return OuiBuiltins.Map(Arg(0), Math.Ceiling);
            case "Each": return Each(c, scope);
            case "Action": return ActionGroup(c, scope);
            case "Set":
                var target = c.Args.Count > 0 && c.Args[0] is OuiStateRef sr ? sr.Name : null;
                var valueExpr = c.Args.Count > 1 ? c.Args[1] : new OuiLiteral(null);
                return One(new OuiActionStep("Set", [target, Value(Eval(valueExpr, false, scope))]) { Deferred = valueExpr, Scope = scope });
            case "Reset":
                return One(new OuiActionStep("Reset", c.Args.OfType<OuiStateRef>().Select(x => (object?)x.Name).ToList()));
            case "Run":
                return One(new OuiActionStep("Run", [c.Args.Count > 0 && c.Args[0] is OuiRef run ? run.Name : null]));
            case "ToAssistant":
                return One(new OuiActionStep("ToAssistant", c.Args.Count > 1 ? [Arg(0), Arg(1)] : [Arg(0)]));
            case "OpenUrl":
                return One(new OuiActionStep("OpenUrl", [Arg(0)]));
        }
        if (_lib.Actions.TryGetValue(c.Name, out var action))
        {
            var (args, valid) = CheckArgs(action, c, scope, true);
            return One(new OuiActionStep(c.Name, args) { Valid = valid });
        }
        if (_lib.Functions.TryGetValue(c.Name, out var fn))
        {
            var (args, valid) = CheckArgs(fn, c, scope, false);
            if (!valid || _inStateDefault || !_lib.FunctionImpls.TryGetValue(c.Name, out var impl))
                return null;
            try
            {
                var named = new Dictionary<string, object?>(StringComparer.Ordinal);
                for (var i = 0; i < fn.Params.Count; i++)
                    named[fn.Params[i].Name] = args[i];
                var result = impl(named);
                if (result is null || Check(new OuiPropDef("return", fn.Returns, false), result, null, "") is { })
                    return result;
                Error("runtime-error", c.Name, null, $"@{c.Name} returned a value of the wrong type");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Error("runtime-error", c.Name, null, $"@{c.Name} threw: {ex.Message}");
            }
            return null;
        }
        Error("unknown-function", c.Name, null, $"@{c.Name} is not a built-in, an action or a library function");
        return null;
    }

    private static OuiAction One(OuiActionStep step) => new([step]);

    // §3.6: arguments by position against the params. Literal arguments report the parser codes, runtime ones
    // runtime-error; a required argument that is null at runtime makes the call null with no error. For an action
    // (§6.3) any invalid argument makes it do nothing.
    private (List<object?> Args, bool Valid) CheckArgs(OuiFunctionDef def, OuiCall c, IReadOnlyDictionary<string, object?> scope, bool isAction)
    {
        var args = new List<object?>();
        var valid = !_inStateDefault;
        for (var i = 0; i < def.Params.Count; i++)
        {
            var p = def.Params[i];
            var path = "/" + p.Name;
            if (i >= c.Args.Count)
            {
                if (p.HasDefault)
                    args.Add(p.Default);
                else
                {
                    if (p.Required)
                    {
                        Error("missing-required", c.Name, path, $"missing required argument \"{p.Name}\"");
                        valid = false;
                    }
                    args.Add(null);
                }
                continue;
            }
            var literal = c.Args[i] is OuiLiteral;
            var value = Value(Eval(c.Args[i], false, scope));
            if (value is null)
            {
                if (p.HasDefault)
                    value = p.Default;
                else if (p.Required)
                {
                    if (literal)
                        Error("null-required", c.Name, path, $"required argument \"{p.Name}\" is null");
                    valid = false;
                }
                args.Add(value);
                continue;
            }
            var saved = _errors.Count;
            if (Check(p, value, c.Name, path) is { } ok)
            {
                args.Add(ok);
                continue;
            }
            if (!literal)
            {
                // Known only at runtime: the check failure reports runtime-error instead of the parser code.
                _errors.RemoveRange(saved, _errors.Count - saved);
                Error("runtime-error", c.Name, path, $"argument \"{p.Name}\" has the wrong type");
            }
            if (p.HasDefault && !isAction)
                args.Add(p.Default);
            else
            {
                args.Add(null);
                if (p.Required || isAction)
                    valid = false;
            }
        }
        if (c.Args.Count > def.Params.Count)
            Error("excess-args", c.Name, null, $"@{c.Name} takes {def.Params.Count} arguments, got {c.Args.Count}");
        return (args, valid);
    }

    // §3.5: the template once per element with the loop variable bound; a non-array gives [].
    private List<object?> Each(OuiCall c, IReadOnlyDictionary<string, object?> scope)
    {
        if (c.Args.Count < 3 || Value(Eval(c.Args[0], false, scope)) is not List<object?> items
            || Value(Eval(c.Args[1], false, scope)) is not string name)
            return [];
        var result = new List<object?>(items.Count);
        foreach (var item in items)
        {
            var inner = new Dictionary<string, object?>(scope, StringComparer.Ordinal) { [name] = item };
            if (Eval(c.Args[2], true, inner) is var v && !ReferenceEquals(v, Omit))
                result.Add(v);
        }
        return result;
    }
}
