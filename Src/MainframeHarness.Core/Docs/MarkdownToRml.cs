using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace MainframeHarness.Core.Docs;

/// <summary>
/// Markdown to an RML fragment (well-formed XML). Classes: md-h1..md-h4, md-p, md-bold, md-italic, md-code, md-link,
/// md-img, md-pre (+ md-lang-x), md-line, md-li (+ md-depth-N), md-bullet, md-li-text, md-quote, md-table, md-th,
/// md-hr, md-frontmatter. Not supported (shown as plain text): setext headings, indented code blocks, hard line breaks,
/// reference links, strikethrough, task boxes, raw HTML.
/// </summary>
public static partial class MarkdownToRml
{
    public static string Convert(string markdown)
    {
        try
        {
            var lines = FrontMatter.SplitLines(Sanitize(markdown ?? ""));
            var sb = new StringBuilder();
            FrontMatter.Parse(lines, out var start);
            if (start > 0)
                Pre(sb, lines[1..(start - 1)], null, "md-pre md-frontmatter");
            Blocks(sb, lines.Skip(start).ToList());
            return sb.ToString();
        }
        catch (Exception)
        {
            return $"<p class=\"md-p\">{Esc(Sanitize(markdown ?? ""))}</p>";
        }
    }

    /// <summary>Plain text as RML: characters XML cannot hold dropped, markup characters and braces escaped.</summary>
    public static string Escape(string text) => Esc(Sanitize(text));

    /// <summary>A code block (md-pre), as a fenced block renders.</summary>
    public static string CodeBlock(string code, string? language)
    {
        var sb = new StringBuilder();
        Pre(sb, FrontMatter.SplitLines(Sanitize(code)), language, "md-pre");
        return sb.ToString();
    }

    private static string Sanitize(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                sb.Append(s[i]).Append(s[i + 1]);
                i++;
            }
            else if (XmlConvert.IsXmlChar(s[i]))
                sb.Append(s[i]);
        }

        return sb.ToString();
    }

    // Braces too: RmlUi rejects a whole fragment that holds a stray {{ or }} (data-expression syntax).
    private static string Esc(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;")
            .Replace("{", "&#123;").Replace("}", "&#125;");

    [GeneratedRegex(@"^ {0,3}(#{1,6})\s+(.*?)(\s+#+)?\s*$")]
    private static partial Regex HeadingRx();

    [GeneratedRegex(@"^ {0,3}([-*_])( ?\1){2,}\s*$")]
    private static partial Regex RuleRx();

    [GeneratedRegex(@"^(\s*)([-*+]|\d+[.)])\s+(.*)$")]
    private static partial Regex ListRx();

    [GeneratedRegex(@"^\s*\|?\s*:?-{1,}:?\s*(\|\s*:?-{1,}:?\s*)*\|?\s*$")]
    private static partial Regex TableSepRx();

    [GeneratedRegex(@"^\s*(```|~~~)\s*([A-Za-z0-9_+#.-]*)")]
    private static partial Regex FenceRx();

    private static bool IsFence(string l) => FenceRx().IsMatch(l);
    private static bool IsQuote(string l) => l.TrimStart().StartsWith('>');
    private static bool IsRule(string l) => RuleRx().IsMatch(l);
    private static bool IsTableStart(List<string> ls, int i) =>
        i + 1 < ls.Count && ls[i].Contains('|') && ls[i + 1].Contains('-') && TableSepRx().IsMatch(ls[i + 1]) && ls[i + 1].Contains('|');

    private static bool StartsBlock(List<string> ls, int i) =>
        IsFence(ls[i]) || HeadingRx().IsMatch(ls[i]) || IsRule(ls[i]) || IsQuote(ls[i]) || ListRx().IsMatch(ls[i])
        || ls[i].TrimStart().StartsWith("<!--", StringComparison.Ordinal) || IsTableStart(ls, i);

    private static void Blocks(StringBuilder sb, List<string> ls)
    {
        var i = 0;
        while (i < ls.Count)
        {
            var line = ls[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }

            var fence = FenceRx().Match(line);
            if (fence.Success)
            {
                var marker = fence.Groups[1].Value;
                var body = new List<string>();
                var indent = line.Length - line.TrimStart().Length;
                for (i++; i < ls.Count && !ls[i].TrimStart().StartsWith(marker, StringComparison.Ordinal); i++)
                    body.Add(ls[i].Length >= indent && ls[i][..indent].All(c => c == ' ') ? ls[i][indent..] : ls[i].TrimStart());
                i++; // closing fence (or end)
                Pre(sb, body, fence.Groups[2].Value, "md-pre");
                continue;
            }

            if (line.TrimStart().StartsWith("<!--", StringComparison.Ordinal))
            {
                while (i < ls.Count && !ls[i].Contains("-->"))
                    i++;
                i++;
                continue;
            }

            var h = HeadingRx().Match(line);
            if (h.Success)
            {
                var n = Math.Min(h.Groups[1].Length, 4);
                sb.Append($"<h{n} class=\"md-h{n}\">{Inline(h.Groups[2].Value)}</h{n}>\n");
                i++;
                continue;
            }

            if (IsRule(line))
            {
                sb.Append("<hr class=\"md-hr\"/>\n");
                i++;
                continue;
            }

            if (IsQuote(line))
            {
                var inner = new List<string>();
                for (; i < ls.Count && (IsQuote(ls[i]) || (inner.Count > 0 && !string.IsNullOrWhiteSpace(ls[i]) && !StartsBlock(ls, i))); i++)
                {
                    var t = ls[i].TrimStart();
                    inner.Add(t.StartsWith('>') ? (t.Length > 1 && t[1] == ' ' ? t[2..] : t[1..]) : t);
                }

                sb.Append("<div class=\"md-quote\">\n");
                Blocks(sb, inner);
                sb.Append("</div>\n");
                continue;
            }

            if (IsTableStart(ls, i))
            {
                Table(sb, ls, ref i);
                continue;
            }

            if (ListRx().IsMatch(line))
            {
                List(sb, ls, ref i);
                continue;
            }

            var para = new List<string>();
            for (; i < ls.Count && !string.IsNullOrWhiteSpace(ls[i]) && (para.Count == 0 || !StartsBlock(ls, i)); i++)
                para.Add(ls[i].Trim());
            sb.Append($"<p class=\"md-p\">{Inline(string.Join(' ', para))}</p>\n");
        }
    }

    private static void Pre(StringBuilder sb, IEnumerable<string> lines, string? lang, string cls)
    {
        var safe = lang is { Length: > 0 } ? Regex.Replace(lang.ToLowerInvariant(), "[^a-z0-9_+-]", "") : "";
        sb.Append($"<div class=\"{cls}{(safe.Length > 0 ? " md-lang-" + safe : "")}\">\n");
        foreach (var raw in lines)
        {
            var line = raw.Replace("\t", "    ");
            sb.Append("<div class=\"md-line\">");
            if (line.Length == 0)
                sb.Append("&#160;");
            for (var k = 0; k < line.Length; k++)
                sb.Append(line[k] == ' ' && (k == 0 || line[k - 1] == ' ') ? "&#160;" : Esc(line[k].ToString()));
            sb.Append("</div>\n");
        }

        sb.Append("</div>\n");
    }

    private static void List(StringBuilder sb, List<string> ls, ref int i)
    {
        var indents = new List<int>(); // indent of each open depth
        string? text = null;
        string marker = "";
        var depth = 0;
        while (i < ls.Count)
        {
            var m = ListRx().Match(ls[i]);
            if (!m.Success && string.IsNullOrWhiteSpace(ls[i]))
            {
                // a blank line continues the list only when the next line is another item
                if (i + 1 < ls.Count && ListRx().IsMatch(ls[i + 1]))
                {
                    i++;
                    continue;
                }

                break;
            }

            if (m.Success && !IsRule(ls[i]))
            {
                Flush();
                var indent = m.Groups[1].Value.Replace("\t", "    ").Length;
                while (indents.Count > 0 && indent < indents[^1])
                    indents.RemoveAt(indents.Count - 1);
                if (indents.Count == 0 || indent > indents[^1])
                    indents.Add(indent);
                depth = indents.Count - 1;
                marker = m.Groups[2].Value;
                text = m.Groups[3].Value.Trim();
                i++;
            }
            else if (text is not null && !StartsBlock(ls, i))
            {
                text += " " + ls[i].Trim();
                i++;
            }
            else
                break;
        }

        Flush();

        void Flush()
        {
            if (text is null)
                return;
            var bullet = char.IsDigit(marker[0]) ? Esc(marker) : depth == 0 ? "&#8226;" : "-";
            sb.Append($"<div class=\"md-li md-depth-{depth}\"><span class=\"md-bullet\">{bullet}</span> <span class=\"md-li-text\">{Inline(text)}</span></div>\n");
            text = null;
        }
    }

    private static List<string> Cells(string row)
    {
        var cells = new List<string>();
        var cur = new StringBuilder();
        var code = false;
        row = row.Trim();
        if (row.StartsWith('|'))
            row = row[1..];
        for (var k = 0; k < row.Length; k++)
        {
            var c = row[k];
            if (c == '\\' && k + 1 < row.Length && row[k + 1] == '|')
            {
                cur.Append('|');
                k++;
            }
            else if (c == '`')
            {
                code = !code;
                cur.Append(c);
            }
            else if (c == '|' && !code)
            {
                cells.Add(cur.ToString().Trim());
                cur.Clear();
            }
            else
                cur.Append(c);
        }

        if (cur.ToString().Trim().Length > 0 || cells.Count == 0)
            cells.Add(cur.ToString().Trim());
        return cells;
    }

    private static void Table(StringBuilder sb, List<string> ls, ref int i)
    {
        var head = Cells(ls[i]);
        var width = head.Count;
        sb.Append("<table class=\"md-table\">\n<thead><tr>");
        foreach (var c in head)
            sb.Append($"<td class=\"md-th\">{Inline(c)}</td>");
        sb.Append("</tr></thead>\n<tbody>\n");
        for (i += 2; i < ls.Count && !string.IsNullOrWhiteSpace(ls[i]) && ls[i].Contains('|'); i++)
        {
            var cells = Cells(ls[i]);
            sb.Append("<tr>");
            for (var k = 0; k < width; k++)
                sb.Append($"<td>{(k < cells.Count ? Inline(cells[k]) : "")}</td>");
            sb.Append("</tr>\n");
        }

        sb.Append("</tbody>\n</table>\n");
    }

    // ---- inline ----

    private static string Inline(string s)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '\\' && i + 1 < s.Length && char.IsPunctuation(s[i + 1]) || c == '\\' && i + 1 < s.Length && char.IsSymbol(s[i + 1]))
            {
                sb.Append(Esc(s[i + 1].ToString()));
                i += 2;
            }
            else if (c == '`')
            {
                var run = 0;
                while (i + run < s.Length && s[i + run] == '`')
                    run++;
                var close = s.IndexOf(new string('`', run), i + run, StringComparison.Ordinal);
                if (close < 0)
                {
                    sb.Append(new string('`', run));
                    i += run;
                }
                else
                {
                    sb.Append($"<span class=\"md-code\">{Esc(s[(i + run)..close].Trim())}</span>");
                    i = close + run;
                }
            }
            else if (c == '!' && i + 1 < s.Length && s[i + 1] == '[' && TryLink(s, i + 1, out var alt, out _, out var imgEnd))
            {
                sb.Append($"<span class=\"md-img\">[image: {Esc(alt)}]</span>");
                i = imgEnd;
            }
            else if (c == '[' && TryLink(s, i, out var text, out var url, out var end))
            {
                sb.Append($"<a class=\"md-link\" href=\"{Esc(url)}\">{Inline(text)}</a>");
                i = end;
            }
            else if (c == '<' && s.AsSpan(i).StartsWith("<!--") && s.IndexOf("-->", i, StringComparison.Ordinal) is var cend and >= 0)
                i = cend + 3;
            else if (c == '<' && Regex.Match(s[i..], @"^<((?:https?|mailto):[^\s<>]+)>") is { Success: true } auto)
            {
                sb.Append($"<a class=\"md-link\" href=\"{Esc(auto.Groups[1].Value)}\">{Esc(auto.Groups[1].Value)}</a>");
                i += auto.Length;
            }
            else if (c == 'h' && (i == 0 || !char.IsLetterOrDigit(s[i - 1])) && Regex.Match(s[i..], @"^https?://[^\s<>()\[\]]+") is { Success: true } bare)
            {
                var url2 = bare.Value.TrimEnd('.', ',', ';', ':', '!', '?', '*', '_', '`');
                sb.Append($"<a class=\"md-link\" href=\"{Esc(url2)}\">{Esc(url2)}</a>");
                i += url2.Length;
            }
            else if ((c == '*' || c == '_') && TryEmphasis(s, i, out var html, out var next))
            {
                sb.Append(html);
                i = next;
            }
            else
            {
                sb.Append(Esc(c.ToString()));
                i++;
            }
        }

        return sb.ToString();
    }

    private static bool TryEmphasis(string s, int i, out string html, out int next)
    {
        html = "";
        next = i;
        var c = s[i];
        var bold = i + 1 < s.Length && s[i + 1] == c;
        var len = bold ? 2 : 1;
        var from = i + len;
        if (from >= s.Length || char.IsWhiteSpace(s[from]))
            return false;
        if (c == '_' && i > 0 && char.IsLetterOrDigit(s[i - 1]))
            return false;
        var marker = new string(c, len);
        for (var j = from; j < s.Length; j++)
        {
            if (s[j] == '`') // skip code spans
            {
                var close = s.IndexOf('`', j + 1);
                if (close < 0)
                    break;
                j = close;
                continue;
            }

            if (s[j] != c)
                continue;
            if (!bold && j + 1 < s.Length && s[j + 1] == c)
            {
                j++; // a nested ** inside *...*
                continue;
            }

            if (bold && !(j + 1 < s.Length && s[j + 1] == c))
                continue;
            if (char.IsWhiteSpace(s[j - 1]) || j == from)
                continue;
            if (c == '_' && j + len < s.Length && char.IsLetterOrDigit(s[j + len]))
                continue;
            var inner = Inline(s[from..j]);
            html = $"<span class=\"{(bold ? "md-bold" : "md-italic")}\">{inner}</span>";
            next = j + len;
            return true;
        }

        return false;
    }

    /// <summary>Reads <c>[text](url)</c> at <paramref name="i"/> (which is the <c>[</c>).</summary>
    private static bool TryLink(string s, int i, out string text, out string url, out int end)
    {
        text = url = "";
        end = i;
        var depth = 0;
        var j = i;
        for (; j < s.Length; j++)
        {
            if (s[j] == '\\') j++;
            else if (s[j] == '[') depth++;
            else if (s[j] == ']' && --depth == 0) break;
        }

        if (j >= s.Length - 1 || s[j + 1] != '(')
            return false;
        var k = j + 2;
        var paren = 1;
        for (; k < s.Length; k++)
        {
            if (s[k] == '(') paren++;
            else if (s[k] == ')' && --paren == 0) break;
        }

        if (k >= s.Length)
            return false;
        text = s[(i + 1)..j];
        url = s[(j + 2)..k].Trim();
        var sp = url.IndexOf(' ');
        if (sp > 0)
            url = url[..sp]; // drop the title
        url = url.Trim('<', '>');
        end = k + 1;
        return true;
    }
}
