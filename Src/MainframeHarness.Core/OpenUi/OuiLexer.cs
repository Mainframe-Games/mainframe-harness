using System.Globalization;
using System.Text;

namespace MainframeHarness.Core.OpenUi;

internal enum OuiTok { Ident, State, Func, String, Number, Op, Newline }

/// <summary>A token. <see cref="Text"/> is the identifier, the operator, the decoded string or the number's source
/// text (a number after <c>.</c> is a field name); <see cref="Start"/>/<see cref="End"/> are offsets in the source.</summary>
internal readonly record struct OuiToken(OuiTok Kind, string Text, int Start, int End, double Number = 0)
{
    public bool Is(string op) => Kind == OuiTok.Op && Text == op;
}

/// <summary>The lexer of language.md §1.3. Lexing never fails: an unknown character is skipped.</summary>
internal static class OuiLexer
{
    public sealed class Result
    {
        public List<OuiToken> Tokens { get; } = [];

        /// <summary>The quote of a string still open at the end of the text, or '\0'.</summary>
        public char OpenQuote { get; set; }

        /// <summary>The text ended right after the backslash of an escape inside the open string.</summary>
        public bool MidEscape { get; set; }
    }

    private static readonly string[] TwoCharOps = ["==", "!=", ">=", "<=", "&&", "||"];

    public static Result Lex(string s)
    {
        var r = new Result();
        var t = r.Tokens;
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            var start = i;
            if (c == '\n' || (c == '\r' && i + 1 < s.Length && s[i + 1] == '\n'))
            {
                i += c == '\r' ? 2 : 1;
                t.Add(new(OuiTok.Newline, "\n", start, i));
                continue;
            }
            if (c is ' ' or '\t' or '\r')
            {
                i++;
                continue;
            }
            if (char.IsAsciiLetter(c) || c == '_' || ((c is '$' or '@') && i + 1 < s.Length && IsIdentStart(s[i + 1])))
            {
                var kind = c == '$' ? OuiTok.State : c == '@' ? OuiTok.Func : OuiTok.Ident;
                if (kind != OuiTok.Ident)
                    i++;
                var nameStart = i;
                while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '_'))
                    i++;
                // A state name keeps its "$"; a function name drops its "@".
                t.Add(new(kind, kind == OuiTok.State ? s[start..i] : s[nameStart..i], start, i));
                continue;
            }
            if (c is '"' or '\'')
            {
                i = LexString(s, i, r, out var text);
                t.Add(new(OuiTok.String, text, start, i));
                continue;
            }
            var minusNumber = c == '-' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1]) && !(t.Count > 0 && IsValue(t[^1]));
            if (char.IsAsciiDigit(c) || minusNumber)
            {
                i = LexNumber(s, i, out var value);
                t.Add(new(OuiTok.Number, s[start..i], start, i, value));
                continue;
            }
            if (i + 1 < s.Length && Array.IndexOf(TwoCharOps, s.Substring(i, 2)) >= 0)
            {
                t.Add(new(OuiTok.Op, s.Substring(i, 2), start, i + 2));
                i += 2;
                continue;
            }
            if (c is '&' or '|')
            {
                t.Add(new(OuiTok.Op, c == '&' ? "&&" : "||", start, ++i));
                continue;
            }
            if ("=><+-*/%!?:.,()[]{}".Contains(c))
            {
                t.Add(new(OuiTok.Op, c.ToString(), start, ++i));
                continue;
            }
            i++; // matches no rule: skipped
        }
        return r;
    }

    private static bool IsIdentStart(char c) => char.IsAsciiLetter(c) || c == '_';

    // A value ends here, so a following "-" is subtraction: a literal, a reference, ")" or "]" (not "}").
    private static bool IsValue(OuiToken t) =>
        t.Kind is OuiTok.Ident or OuiTok.State or OuiTok.String or OuiTok.Number || t.Is(")") || t.Is("]");

    private static int LexNumber(string s, int i, out double value)
    {
        var start = i;
        if (s[i] == '-')
            i++;
        while (i < s.Length && char.IsAsciiDigit(s[i]))
            i++;
        if (i + 1 < s.Length && s[i] == '.' && char.IsAsciiDigit(s[i + 1]))
        {
            i++;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
                i++;
        }
        var mantissaEnd = i;
        if (i < s.Length && (s[i] | 0x20) == 'e')
        {
            // Always an exponent marker, even with no digits after it.
            i++;
            if (i < s.Length && s[i] is '+' or '-')
                i++;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
                i++;
        }
        // shortcut: a dangling exponent ("1e") is implementation-defined (§1.6); it reads as its mantissa.
        if (!double.TryParse(s.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            value = double.Parse(s.AsSpan(start, mantissaEnd - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        return i;
    }

    private static int LexString(string s, int i, Result r, out string text)
    {
        var quote = s[i++];
        var sb = new StringBuilder();
        while (i < s.Length)
        {
            var c = s[i];
            if (c == quote)
            {
                text = sb.ToString();
                return i + 1;
            }
            if (c != '\\')
            {
                sb.Append(c);
                i++;
                continue;
            }
            if (i + 1 >= s.Length)
            {
                r.MidEscape = true;
                i++;
                break;
            }
            var e = s[i + 1];
            i += 2;
            switch (e)
            {
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case '\\': sb.Append('\\'); break;
                case '\'' when quote == '\'': sb.Append('\''); break;
                case '"' when quote == '"': sb.Append('"'); break;
                case '/' when quote == '"': sb.Append('/'); break;
                case 'b' when quote == '"': sb.Append('\b'); break;
                case 'f' when quote == '"': sb.Append('\f'); break;
                case 'r' when quote == '"': sb.Append('\r'); break;
                case 'u' when quote == '"' && i + 4 <= s.Length
                    && ushort.TryParse(s.AsSpan(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var u):
                    sb.Append((char)u);
                    i += 4;
                    break;
                default: sb.Append('\\').Append(e); break; // any other escaped character is kept as is
            }
        }
        r.OpenQuote = quote;
        text = sb.ToString();
        return i;
    }
}
