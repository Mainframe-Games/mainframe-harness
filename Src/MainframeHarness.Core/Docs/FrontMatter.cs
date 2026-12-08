namespace MainframeHarness.Core.Docs;

/// <summary>The <c>---</c> block at the top of a markdown file: flat <c>key: value</c> lines.</summary>
internal static class FrontMatter
{
    /// <summary>Parses the block; <paramref name="bodyStart"/> is the first line after it (0 when there is none).</summary>
    public static Dictionary<string, string> Parse(IReadOnlyList<string> lines, out int bodyStart)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        bodyStart = 0;
        if (lines.Count == 0 || lines[0].Trim() != "---")
            return map;
        for (var i = 1; i < lines.Count; i++)
        {
            if (lines[i].Trim() == "---")
            {
                bodyStart = i + 1;
                return map;
            }

            var colon = lines[i].IndexOf(':');
            if (colon > 0)
                map[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim().Trim('"', '\'');
        }

        map.Clear(); // never closed: not front matter
        return map;
    }

    public static string[] SplitLines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
}
