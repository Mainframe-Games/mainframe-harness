namespace MainframeHarness.Core.OpenUi;

// The expression tree of language.md §1.5-1.6.
internal abstract record OuiExpr;
internal sealed record OuiLiteral(object? Value) : OuiExpr;
internal sealed record OuiArrayExpr(IReadOnlyList<OuiExpr> Items) : OuiExpr;
internal sealed record OuiObjectExpr(IReadOnlyList<(string Key, OuiExpr Value)> Entries) : OuiExpr;
/// <summary>A component call (<c>Card(...)</c>, <c>Query</c>, <c>Mutation</c>, <c>Action</c>) or, with
/// <see cref="IsFunction"/>, an <c>@</c> call.</summary>
internal sealed record OuiCall(string Name, bool IsFunction, IReadOnlyList<OuiExpr> Args) : OuiExpr;
/// <summary>A bare name: a statement reference, or a loop variable of <c>@Each</c>.</summary>
internal sealed record OuiRef(string Name) : OuiExpr;
internal sealed record OuiStateRef(string Name) : OuiExpr;
internal sealed record OuiMember(OuiExpr Target, string Field) : OuiExpr;
internal sealed record OuiIndex(OuiExpr Target, OuiExpr Index) : OuiExpr;
internal sealed record OuiUnary(string Op, OuiExpr Operand) : OuiExpr;
internal sealed record OuiBinary(string Op, OuiExpr Left, OuiExpr Right) : OuiExpr;
internal sealed record OuiTernary(OuiExpr Condition, OuiExpr Then, OuiExpr Else) : OuiExpr;
/// <summary><c>$name = expression</c> inside an expression: a binding assignment (§1.5).</summary>
internal sealed record OuiAssign(string Name, OuiExpr Value) : OuiExpr;

public enum OuiStatementKind { Value, State, Query, Mutation }

/// <summary>One statement: <c>name = expression</c>, classified as in language.md §2.1.</summary>
public sealed class OuiStatement
{
    public required string Name { get; init; }
    public required OuiStatementKind Kind { get; init; }
    internal OuiExpr Expr { get; init; } = null!;

    /// <summary>The statement's prepared source text (used by the edit merge).</summary>
    public required string Source { get; init; }

    /// <summary>Parsing needed implicit closing (an unterminated string or bracket).</summary>
    public bool Closed { get; init; }
}

/// <summary>Parses one statement's tokens. A statement that is not <c>name = expression</c>, or whose expression
/// does not parse, yields null and is skipped.</summary>
internal sealed class OuiParser
{
    private static readonly HashSet<string> BuiltinNames =
        ["Count", "First", "Last", "Sum", "Avg", "Min", "Max", "Filter", "Sort", "Round", "Abs", "Floor", "Ceil", "Each"];

    private readonly List<OuiToken> _t;
    private int _i;

    private OuiParser(List<OuiToken> tokens) => _t = tokens;

    public static OuiStatement? ParseStatement(List<OuiToken> tokens, string source, bool closed)
    {
        // Newlines inside a statement are whitespace (they only end statements at depth zero, §1.4).
        var t = tokens.Where(x => x.Kind != OuiTok.Newline).ToList();
        if (t.Count < 3 || t[0].Kind is not (OuiTok.Ident or OuiTok.State) || !t[1].Is("="))
            return null;
        var p = new OuiParser(t) { _i = 2 };
        OuiExpr expr;
        try
        {
            expr = p.Expression();
        }
        catch (FormatException)
        {
            return null;
        }
        // Trailing tokens after a complete expression are implementation-defined (§1.6): ignored.
        var kind = expr is OuiCall { IsFunction: false, Name: "Query" } ? OuiStatementKind.Query
            : expr is OuiCall { IsFunction: false, Name: "Mutation" } ? OuiStatementKind.Mutation
            : t[0].Kind == OuiTok.State ? OuiStatementKind.State
            : OuiStatementKind.Value;
        return new OuiStatement { Name = t[0].Text, Kind = kind, Expr = expr, Source = source, Closed = closed };
    }

    private OuiToken? Peek => _i < _t.Count ? _t[_i] : null;
    private bool At(string op) => Peek is { } p && p.Is(op);

    private OuiToken Next() => _i < _t.Count ? _t[_i++] : throw new FormatException("unexpected end");

    private void Expect(string op)
    {
        if (!At(op))
            throw new FormatException($"expected {op}");
        _i++;
    }

    private OuiExpr Expression() => Ternary();

    private OuiExpr Ternary()
    {
        var cond = Binary(0);
        if (!At("?"))
            return cond;
        _i++;
        var then = Ternary();
        Expect(":");
        return new OuiTernary(cond, then, Ternary());
    }

    private static readonly string[][] Levels =
        [["||"], ["&&"], ["==", "!="], [">", "<", ">=", "<="], ["+", "-"], ["*", "/", "%"]];

    private OuiExpr Binary(int level)
    {
        if (level == Levels.Length)
            return Unary();
        var left = Binary(level + 1);
        while (Peek is { Kind: OuiTok.Op } op && Levels[level].Contains(op.Text))
        {
            _i++;
            left = new OuiBinary(op.Text, left, Binary(level + 1));
        }
        return left;
    }

    private OuiExpr Unary()
    {
        if (At("!") || At("-"))
        {
            var op = Next().Text;
            return new OuiUnary(op, Unary());
        }
        return Postfix();
    }

    private OuiExpr Postfix()
    {
        var e = Primary();
        while (true)
        {
            if (At("."))
            {
                _i++;
                e = new OuiMember(e, Key());
            }
            else if (At("["))
            {
                _i++;
                var index = Expression();
                Expect("]");
                e = new OuiIndex(e, index);
            }
            else
                return e;
        }
    }

    // An object key or a field after ".": a name, string, number (its source text), component name or $name.
    private string Key()
    {
        var k = Next();
        return k.Kind switch
        {
            OuiTok.Ident or OuiTok.String or OuiTok.Number => k.Text,
            OuiTok.State => k.Text[1..],
            _ => "?",
        };
    }

    private OuiExpr Primary()
    {
        var t = Next();
        switch (t.Kind)
        {
            case OuiTok.String:
                return new OuiLiteral(t.Text);
            case OuiTok.Number:
                return new OuiLiteral(t.Number);
            case OuiTok.State:
                if (At("="))
                {
                    _i++;
                    return new OuiAssign(t.Text, Expression());
                }
                return new OuiStateRef(t.Text);
            case OuiTok.Func:
                return new OuiCall(t.Text, true, At("(") ? Arguments("(", ")") : []);
            case OuiTok.Ident:
                switch (t.Text)
                {
                    case "true": return new OuiLiteral(true);
                    case "false": return new OuiLiteral(false);
                    case "null": return new OuiLiteral(null);
                }
                if (char.IsAsciiLetterUpper(t.Text[0]) && At("("))
                {
                    var args = Arguments("(", ")");
                    // Built-ins need the "@": Count(x) is the reference Count, and the arguments are lost (§1.5).
                    return BuiltinNames.Contains(t.Text) ? new OuiRef(t.Text) : new OuiCall(t.Text, false, args);
                }
                return new OuiRef(t.Text);
        }
        if (t.Is("("))
        {
            var e = Expression();
            Expect(")");
            return e;
        }
        if (t.Is("["))
        {
            _i--;
            return new OuiArrayExpr(Arguments("[", "]"));
        }
        if (t.Is("{"))
            return ObjectBody();
        throw new FormatException($"unexpected {t.Text}");
    }

    // Arguments and array elements: commas optional, trailing commas ignored.
    private List<OuiExpr> Arguments(string open, string close)
    {
        Expect(open);
        var list = new List<OuiExpr>();
        while (!At(close))
        {
            if (Peek is null)
                throw new FormatException("unclosed");
            if (At(","))
            {
                _i++;
                continue;
            }
            list.Add(Expression());
        }
        _i++;
        return list;
    }

    private OuiObjectExpr ObjectBody()
    {
        var entries = new List<(string, OuiExpr)>();
        while (!At("}"))
        {
            if (Peek is null)
                throw new FormatException("unclosed");
            if (At(","))
            {
                _i++;
                continue;
            }
            var key = Key();
            Expect(":");
            entries.Add((key, Expression()));
        }
        _i++;
        return new OuiObjectExpr(entries);
    }
}
