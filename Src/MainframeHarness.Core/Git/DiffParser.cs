using System.Globalization;
using System.Text;

namespace MainframeHarness.Core.Git;

/// <summary>Parses the output of <c>git diff</c> / <c>git show --patch</c> (not combined diffs).</summary>
public static class DiffParser
{
    public static IReadOnlyList<FileDiff> Parse(string unifiedDiff)
    {
        var files = new List<FileDiff>();
        var lines = unifiedDiff.Split('\n');
        var i = 0;
        while (i < lines.Length)
        {
            if (!lines[i].StartsWith("diff --git ", StringComparison.Ordinal)) { i++; continue; }
            files.Add(ParseFile(lines, ref i));
        }

        return files;
    }

    private static FileDiff ParseFile(string[] lines, ref int i)
    {
        var diffLine = lines[i];
        var header = new StringBuilder().Append(diffLine).Append('\n');
        i++;
        string? oldPath = null, newPath = null, renameFrom = null, renameTo = null;
        var status = 'M';
        var binary = false;
        while (i < lines.Length && !lines[i].StartsWith("@@", StringComparison.Ordinal) && !lines[i].StartsWith("diff --git ", StringComparison.Ordinal))
        {
            var l = lines[i];
            if (l.StartsWith("new file mode", StringComparison.Ordinal)) status = 'A';
            else if (l.StartsWith("deleted file mode", StringComparison.Ordinal)) status = 'D';
            else if (l.StartsWith("rename from ", StringComparison.Ordinal)) { renameFrom = l[12..]; status = 'R'; }
            else if (l.StartsWith("rename to ", StringComparison.Ordinal)) renameTo = l[10..];
            else if (l.StartsWith("--- ", StringComparison.Ordinal)) oldPath = StripPrefix(l[4..]);
            else if (l.StartsWith("+++ ", StringComparison.Ordinal)) newPath = StripPrefix(l[4..]);
            else if (l.StartsWith("Binary files ", StringComparison.Ordinal) || l.StartsWith("GIT binary patch", StringComparison.Ordinal)) binary = true;
            if (l.Length > 0 || i < lines.Length - 1) header.Append(l).Append('\n');
            i++;
        }

        var hunks = new List<Hunk>();
        while (i < lines.Length && lines[i].StartsWith("@@", StringComparison.Ordinal))
        {
            var h = ParseHunk(lines, ref i);
            if (h is null) break;
            hunks.Add(h);
        }

        string path;
        string? old = null;
        if (status == 'R') { path = renameTo ?? newPath ?? ""; old = renameFrom ?? oldPath; }
        else path = newPath ?? oldPath ?? PathFromDiffLine(diffLine);
        if (status == 'D') path = oldPath ?? path;
        return new FileDiff(path, old, status, binary, hunks, header.ToString());
    }

    private static string? StripPrefix(string p)
    {
        if (p == "/dev/null") return null;
        var t = p.Split('\t')[0]; // git appends a tab after names with spaces
        return t.Length > 2 && t[1] == '/' ? t[2..] : t;
    }

    /// <summary>For a pure mode change or binary file with no ---/+++ lines: both sides have the same path.</summary>
    private static string PathFromDiffLine(string diffLine)
    {
        var s = diffLine["diff --git ".Length..];
        var len = (s.Length - 5) / 2;
        return len > 0 && s.Length == len * 2 + 5 ? s[2..(2 + len)] : s;
    }

    private static Hunk? ParseHunk(string[] lines, ref int i)
    {
        var header = lines[i];
        // @@ -a[,b] +c[,d] @@ section
        var end = header.IndexOf(" @@", 2, StringComparison.Ordinal);
        if (end < 0) return null;
        var parts = header[3..end].Split(' ');
        if (parts.Length != 2) return null;
        var (os, oc) = Range(parts[0][1..]);
        var (ns, nc) = Range(parts[1][1..]);
        i++;
        var list = new List<DiffLine>();
        int oldLine = os, newLine = ns, oldLeft = oc, newLeft = nc;
        while (i < lines.Length)
        {
            var l = lines[i];
            if (l.StartsWith('\\')) { list.Add(new DiffLine(DiffLineKind.NoNewline, l[2..], null, null)); i++; continue; }
            if (oldLeft <= 0 && newLeft <= 0) break;
            if (l.StartsWith('+')) { list.Add(new DiffLine(DiffLineKind.Add, l[1..], null, newLine++)); newLeft--; }
            else if (l.StartsWith('-')) { list.Add(new DiffLine(DiffLineKind.Remove, l[1..], oldLine++, null)); oldLeft--; }
            else { list.Add(new DiffLine(DiffLineKind.Context, l.Length > 0 ? l[1..] : "", oldLine++, newLine++)); oldLeft--; newLeft--; }
            i++;
        }

        return new Hunk(header, os, oc, ns, nc, list);
    }

    private static (int Start, int Count) Range(string s)
    {
        var c = s.IndexOf(',');
        return c < 0
            ? (int.Parse(s, CultureInfo.InvariantCulture), 1)
            : (int.Parse(s[..c], CultureInfo.InvariantCulture), int.Parse(s[(c + 1)..], CultureInfo.InvariantCulture));
    }
}

/// <summary>Builds patches for <c>git apply</c> (stage, unstage or discard one hunk).</summary>
public static class PatchBuilder
{
    /// <summary>A patch that applies exactly <paramref name="hunk"/> of <paramref name="file"/>.</summary>
    public static string ForHunk(FileDiff file, Hunk hunk)
    {
        var sb = new StringBuilder(file.HeaderText);
        if (sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
        sb.Append(hunk.Header).Append('\n');
        foreach (var l in hunk.Lines)
        {
            sb.Append(l.Kind switch
            {
                DiffLineKind.Add => "+",
                DiffLineKind.Remove => "-",
                DiffLineKind.NoNewline => "\\ ",
                _ => " ",
            }).Append(l.Text).Append('\n');
        }

        return sb.ToString();
    }
}
