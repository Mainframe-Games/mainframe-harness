using System.Text;
using System.Text.RegularExpressions;

namespace MainframeHarness.Core.OpenUi;

/// <summary>Prepares a response's text for the lexer (language.md §1.2): marker lines, fence extraction, comment
/// stripping, trimming.</summary>
public static partial class OuiSource
{
    /// <summary>The program text of <paramref name="text"/>. <paramref name="trimEnd"/> is false while streaming: the
    /// newline that ends a statement must survive.</summary>
    public static string Prepare(string text, bool trimEnd = true)
    {
        var lines = text.Split('\n').Where(l => !l.StartsWith("]]>openui:", StringComparison.Ordinal)).ToList();
        var program = StripComments(ExtractFences(lines));
        return trimEnd ? program.Trim() : program.TrimStart();
    }

    private static string ExtractFences(List<string> lines)
    {
        var blocks = new List<(string Tag, List<string> Lines)>();
        var outside = new List<string>();
        List<string>? block = null;
        var inString = false;
        foreach (var line in lines)
        {
            if (!inString && IsFence(line, out var tag, out var rest))
            {
                if (block is null)
                {
                    block = [];
                    blocks.Add((tag, block));
                    if (rest.Length > 0)
                    {
                        block.Add(rest);
                        inString = ScanString(rest, false);
                    }
                }
                else
                    block = null;
                continue;
            }
            if (block is not null)
            {
                block.Add(line);
                inString = ScanString(line, inString);
            }
            else
            {
                outside.Add(line);
                // Outside a block a string opens only on a statement line, so a quote in prose does not count.
                if (inString || StatementLine().IsMatch(line))
                    inString = ScanString(line, inString);
            }
        }
        var program = blocks.Where(b => b.Tag != "openui-js").ToList();
        if (program.Any(b => FirstCodeLine(b.Lines) is { } first && StatementLine().IsMatch(first)))
            return string.Join("\n", program.Select(b => string.Join("\n", b.Lines)));
        if (blocks.Count > 0 && outside.Any(l => StatementLine().IsMatch(l)))
            return string.Join("\n", outside);
        return string.Join("\n", lines);
    }

    private static bool IsFence(string line, out string tag, out string rest)
    {
        tag = rest = "";
        var t = line.TrimStart(' ', '\t').TrimEnd('\r');
        if (!t.StartsWith("```", StringComparison.Ordinal))
            return false;
        var after = t[3..];
        if (after.Contains("```", StringComparison.Ordinal))
            return false; // inline code
        var i = 0;
        while (i < after.Length && (char.IsAsciiLetterOrDigit(after[i]) || after[i] is '-' or '_'))
            i++;
        tag = after[..i];
        rest = after[i..].Trim();
        return true;
    }

    private static string? FirstCodeLine(List<string> lines) =>
        lines.Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal) && !l.StartsWith('#'));

    // Whether a double-quoted string is still open at the end of the line. Single-quoted strings and comments do not
    // shield a fence, but a quote inside them does not open a string either.
    private static bool ScanString(string line, bool inString)
    {
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inString)
            {
                if (c == '\\') i++;
                else if (c == '"') inString = false;
                continue;
            }
            if (c == '"')
                inString = true;
            else if (c == '\'')
            {
                for (i++; i < line.Length && line[i] != '\''; i++)
                    if (line[i] == '\\') i++;
            }
            else if (c == '#' || (c == '/' && i + 1 < line.Length && line[i + 1] == '/'))
                break;
        }
        return inString;
    }

    /// <summary>Removes <c>//</c> and <c>#</c> comments outside strings (multi-line strings included).</summary>
    internal static string StripComments(string text)
    {
        var sb = new StringBuilder(text.Length);
        char quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < text.Length)
                    sb.Append(text[++i]);
                else if (c == quote)
                    quote = '\0';
                continue;
            }
            if (c is '"' or '\'')
                quote = c;
            else if (c == '#' || (c == '/' && i + 1 < text.Length && text[i + 1] == '/'))
            {
                while (i < text.Length && text[i] != '\n')
                    i++;
                if (i < text.Length)
                    sb.Append('\n');
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"^\s*\$?[A-Za-z_][A-Za-z0-9_]*\s*=(?!=)")]
    internal static partial Regex StatementLine();
}
