using System.Text;

namespace MainframeHarness.Core.Claude;

/// <summary>
/// Makes an RML fragment selectable: every word becomes its own span, so a drag over the transcript can highlight a
/// range of them. RmlUi has no document-wide text selection, and it hit-tests elements, not glyphs: one element per
/// word is the smallest piece the UI can find under the mouse.
/// </summary>
public static class SelectableRml
{
    /// <summary>
    /// Wraps each word of <paramref name="rml"/>, with the spacing that follows it, in a span numbered from
    /// <paramref name="words"/>'s length, and appends its plain text to <paramref name="words"/>: those laid end to
    /// end are the text a selection copies.
    /// </summary>
    public static string Wrap(string rml, List<string> words)
    {
        var sb = new StringBuilder(rml.Length * 2);
        var i = 0;
        while (i < rml.Length)
        {
            if (rml[i] == '<')
            {
                var end = rml.IndexOf('>', i);
                if (end < 0)
                {
                    sb.Append(rml, i, rml.Length - i);
                    break;
                }

                sb.Append(rml, i, end - i + 1);
                i = end + 1;
                continue;
            }

            var text = rml.IndexOf('<', i) is var next && next >= 0 ? next : rml.Length;
            WrapWords(sb, rml.AsSpan(i, text - i), words, betweenTags: i > 0 && next >= 0);
            i = text;
        }

        return sb.ToString();
    }

    private static void WrapWords(StringBuilder sb, ReadOnlySpan<char> text, List<string> words, bool betweenTags)
    {
        var i = 0;
        while (i < text.Length && char.IsWhiteSpace(text[i]))
            i++;
        if (i == text.Length)
        {
            // Only whitespace. RmlUi drops a text node of nothing but whitespace: between two inline elements
            // ("</b> <code>") that loses the space between them, so a run of spaces becomes a non-breaking one. A run
            // with a line break is the gap between blocks and stays as it is.
            if (betweenTags && text.Length > 0 && text.IndexOf('\n') < 0)
            {
                sb.Append("<span class=\"w\" data-w=\"").Append(words.Count).Append("\">&#160;</span>");
                words.Add(" ");
            }
            else
            {
                sb.Append(text);
            }

            return;
        }

        // Whitespace before the first word (the space after "</code>") goes inside that word's span, for the same reason.
        var leading = i;
        i = 0;
        while (i < text.Length)
        {
            var start = i;
            i = Math.Max(i, leading);
            while (i < text.Length && !char.IsWhiteSpace(text[i]))
                i++;
            while (i < text.Length && char.IsWhiteSpace(text[i]))
                i++;
            // The spacing goes inside the span: RmlUi drops whitespace standing alone between two elements, and
            // keeping it there makes the words laid end to end the text a selection copies.
            var word = text[start..i];
            sb.Append("<span class=\"w\" data-w=\"").Append(words.Count).Append("\">").Append(word).Append("</span>");
            words.Add(Unescape(word));
        }
    }

    /// <summary>The plain text of a word the markup escaped (see Markup.E), for the clipboard.</summary>
    private static string Unescape(ReadOnlySpan<char> word)
    {
        if (word.IndexOf('&') < 0)
            return word.ToString();
        var sb = new StringBuilder(word.Length);
        for (var i = 0; i < word.Length; i++)
        {
            if (word[i] != '&')
            {
                sb.Append(word[i]);
                continue;
            }

            var end = word[i..].IndexOf(';');
            var name = end < 0 ? default : word.Slice(i + 1, end - 1);
            var plain = name switch
            {
                "amp" => "&",
                "lt" => "<",
                "gt" => ">",
                "quot" => "\"",
                "#39" => "'",
                "#123" => "{",
                "#125" => "}",
                "#160" => " ",
                _ => null,
            };
            if (plain is null)
            {
                sb.Append(word[i]);
                continue;
            }

            sb.Append(plain);
            i += end;
        }

        return sb.ToString();
    }
}
