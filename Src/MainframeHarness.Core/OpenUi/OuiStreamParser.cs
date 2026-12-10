using System.Text;

namespace MainframeHarness.Core.OpenUi;

/// <summary>A parsed program: its statements, later definitions winning (language.md §2.4).</summary>
public sealed class OuiProgram
{
    public OuiProgram(IEnumerable<OuiStatement> statements, bool incomplete, bool hasText)
    {
        foreach (var s in statements)
            Statements[s.Name] = s;
        Incomplete = incomplete;
        HasText = hasText;
    }

    /// <summary>By name, in the order names first appear.</summary>
    public Dictionary<string, OuiStatement> Statements { get; } = new(StringComparer.Ordinal);

    /// <summary>The input ended inside an unclosed string or bracket.</summary>
    public bool Incomplete { get; }

    /// <summary>The prepared text was not empty (no statements from non-empty text is <c>parse-failed</c>).</summary>
    public bool HasText { get; }

    /// <summary>Parses a complete text: one chunk, then the end of the stream.</summary>
    public static OuiProgram Parse(string text)
    {
        var p = new OuiStreamParser();
        p.Push(text);
        return p.End();
    }
}

/// <summary>The streaming parser of language.md §4: a valid program after every chunk, and at the end the same
/// result as a batch parse.</summary>
public sealed class OuiStreamParser
{
    private readonly StringBuilder _buffer = new();
    private readonly List<OuiStatement> _completed = [];
    private string _completedPrefix = "";

    public OuiProgram Push(string chunk)
    {
        _buffer.Append(chunk);
        return Current(false);
    }

    /// <summary>The host ends the stream: the pending tail is closed and completed.</summary>
    public OuiProgram End() => Current(true);

    private OuiProgram Current(bool final)
    {
        var prepared = OuiSource.Prepare(_buffer.ToString(), trimEnd: final);
        if (!prepared.StartsWith(_completedPrefix, StringComparison.Ordinal))
        {
            // Reconciliation (rule 4): the text changed under the completed prefix, so parse from the start.
            _completedPrefix = "";
            _completed.Clear();
        }
        var tail = prepared[_completedPrefix.Length..];
        var tokens = OuiLexer.Lex(tail).Tokens;
        var segments = Split(tokens);
        var restStart = tail.Length;
        foreach (var (from, to, boundary) in segments)
        {
            if (boundary < 0 || (!final && !HasTokenAfter(tokens, boundary)))
            {
                restStart = tokens[from].Start;
                break;
            }
            // A completed statement (rule 1): parsed once, never changes.
            if (Parse(tokens, from, to, tail, false) is { } st)
                _completed.Add(st);
            restStart = tokens[boundary].End;
        }
        _completedPrefix += tail[..restStart];
        var pending = PendingStatements(tail[restStart..], out var closed);
        if (final)
        {
            _completed.AddRange(pending);
            _completedPrefix = prepared;
            return new OuiProgram(_completed, closed, prepared.Length > 0);
        }
        // Rule 3: a pending statement that needed implicit closing never replaces a completed one.
        var visible = pending.Where(p => !(p.Closed && _completed.Any(c => c.Name == p.Name)));
        return new OuiProgram(_completed.Concat(visible), closed, prepared.Length > 0);
    }

    // The pending tail, implicitly closed (rule 2): an open string is closed (after a "\" when it ends mid-escape),
    // then open brackets are closed in reverse order; a closing bracket that does not match is skipped.
    private static List<OuiStatement> PendingStatements(string rest, out bool closed)
    {
        closed = false;
        if (rest.Trim().Length == 0)
            return [];
        var lexed = OuiLexer.Lex(rest);
        var sb = new StringBuilder(rest);
        if (lexed.OpenQuote != '\0')
        {
            if (lexed.MidEscape)
                sb.Append('\\');
            sb.Append(lexed.OpenQuote);
            closed = true;
        }
        var stack = new Stack<char>();
        foreach (var t in lexed.Tokens)
        {
            if (t.Kind != OuiTok.Op)
                continue;
            switch (t.Text)
            {
                case "(": stack.Push(')'); break;
                case "[": stack.Push(']'); break;
                case "{": stack.Push('}'); break;
                case ")" or "]" or "}" when stack.Count > 0 && stack.Peek() == t.Text[0]: stack.Pop(); break;
            }
        }
        if (stack.Count > 0)
            closed = true;
        while (stack.Count > 0)
            sb.Append(stack.Pop());
        var text = sb.ToString();
        var tokens = OuiLexer.Lex(text).Tokens;
        var list = new List<OuiStatement>();
        var segments = Split(tokens);
        for (var k = 0; k < segments.Count; k++)
        {
            var (from, to, _) = segments[k];
            if (Parse(tokens, from, to, text, closed && k == segments.Count - 1) is { } st)
                list.Add(st);
        }
        return list;
    }

    private static OuiStatement? Parse(List<OuiToken> tokens, int from, int to, string text, bool closed) =>
        OuiParser.ParseStatement(tokens.GetRange(from, to - from), text[tokens[from].Start..tokens[to - 1].End], closed);

    private static bool HasTokenAfter(List<OuiToken> tokens, int boundary)
    {
        for (var i = boundary + 1; i < tokens.Count; i++)
            if (tokens[i].Kind != OuiTok.Newline)
                return true;
        return false;
    }

    /// <summary>Statement boundaries (language.md §1.4): token ranges [from, to) and the index of the newline that
    /// ends each, or -1 for the last one when the text ends inside it.</summary>
    internal static List<(int From, int To, int Boundary)> Split(List<OuiToken> tokens)
    {
        var result = new List<(int, int, int)>();
        var start = -1;
        var depth = new Stack<string>();
        var openTernaries = 0;
        var elseEmpty = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.Kind == OuiTok.Newline)
            {
                if (start < 0 || depth.Count > 0 || openTernaries > 0 || elseEmpty || NextLineStartsWithQuestion(tokens, i))
                    continue;
                result.Add((start, i, i));
                start = -1;
                continue;
            }
            if (start < 0)
            {
                start = i;
                openTernaries = 0;
                elseEmpty = false;
            }
            if (t.Kind == OuiTok.Op)
            {
                switch (t.Text)
                {
                    case "(": depth.Push(")"); break;
                    case "[": depth.Push("]"); break;
                    case "{": depth.Push("}"); break;
                    case ")" or "]" or "}":
                        if (depth.Count > 0 && depth.Peek() == t.Text)
                            depth.Pop();
                        break;
                }
            }
            if (depth.Count == 0 && t.Is("?"))
            {
                openTernaries++;
                elseEmpty = false;
            }
            else if (depth.Count == 0 && t.Is(":") && openTernaries > 0)
            {
                openTernaries--;
                elseEmpty = true; // open until the first complete operand after ":"
            }
            else if (!t.Is("(") && !t.Is("[") && !t.Is("{") && !t.Is("!") && !t.Is("-"))
                elseEmpty = false;
        }
        if (start >= 0)
            result.Add((start, tokens.Count, -1));
        return result;
    }

    private static bool NextLineStartsWithQuestion(List<OuiToken> tokens, int newline)
    {
        for (var i = newline + 1; i < tokens.Count; i++)
            if (tokens[i].Kind != OuiTok.Newline)
                return tokens[i].Is("?");
        return false;
    }
}
