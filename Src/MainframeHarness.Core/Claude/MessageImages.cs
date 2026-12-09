namespace MainframeHarness.Core.Claude;

/// <summary>
/// The pictures a message carries. Attached files go to Claude as absolute paths on their own lines, so that is what
/// the transcript shows; the harness draws the image as well, and keeps the path, which is the part Claude read.
/// </summary>
public static class MessageImages
{
    /// <summary>The extensions the engine's image loader can draw.</summary>
    public static bool IsImage(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".tga" or ".svg";

    /// <summary>Absolute image paths the message gives a line of their own, in the order they appear, without repeats.</summary>
    public static IReadOnlyList<string> From(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return [];
        var found = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().Trim('"');
            if (line.Length > 1 && line[0] == '/' && IsImage(line) && !found.Contains(line, StringComparer.Ordinal))
                found.Add(line);
        }

        return found;
    }
}
