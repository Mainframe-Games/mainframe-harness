namespace MainframeHarness.Core.OpenUi;

/// <summary>An assistant reply split into markdown runs and <c>```openui</c> blocks (docs/design/openui.md).</summary>
public static class OpenUiBlocks
{
    /// <summary>One run: markdown, or (with <see cref="IsOpenUi"/>) a block's program text without its fences.</summary>
    public sealed record Run(bool IsOpenUi, string Text);

    /// <summary>The runs of <paramref name="text"/> in order. An unterminated block runs to the end of the text.</summary>
    // shortcut: the closing fence is the next line that is only ``` (trimmed), so a ``` line inside a multi-line
    // string ends the block early; the spec's string-aware scan (OuiSource) is for whole responses, not needed here.
    public static List<Run> Split(string text)
    {
        var runs = new List<Run>();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var current = new List<string>();
        var inBlock = false;
        foreach (var line in lines)
        {
            var t = line.Trim();
            if (!inBlock && t.StartsWith("```openui", StringComparison.Ordinal) && !t.StartsWith("```openui-", StringComparison.Ordinal))
            {
                Flush(false);
                inBlock = true;
                // Code may follow the tag on the opening line.
                if (t["```openui".Length..].Trim() is { Length: > 0 } rest)
                    current.Add(rest);
                continue;
            }
            if (inBlock && t == "```")
            {
                Flush(true);
                inBlock = false;
                continue;
            }
            current.Add(line);
        }
        Flush(inBlock);
        return runs;

        void Flush(bool isOpenUi)
        {
            var body = string.Join("\n", current);
            current.Clear();
            if (isOpenUi || body.Trim().Length > 0)
                runs.Add(new Run(isOpenUi, body));
        }
    }
}
