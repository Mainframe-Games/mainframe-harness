using System.Globalization;

namespace MainframeHarness.Core.Git;

/// <summary>Parsers for the machine-readable output of git commands; pure functions over strings.</summary>
internal static class GitParsers
{
    public const char FieldSep = '\u001f';
    public const char RecordSep = '\u001e';

    /// <summary>Format for <c>git log</c> / <c>git show</c>: fields split by US, ends with RS.</summary>
    public const string CommitFormat = "%H%x1f%h%x1f%P%x1f%an%x1f%ae%x1f%aI%x1f%D%x1f%s";

    public static GitStatus ParseStatus(string text)
    {
        string? branch = null, upstream = null;
        int ahead = 0, behind = 0;
        var detached = false;
        var entries = new List<StatusEntry>();
        var tokens = text.Split('\0');
        for (var i = 0; i < tokens.Length; i++)
        {
            var t = tokens[i];
            if (t.Length == 0) continue;
            switch (t[0])
            {
                case '#':
                    if (t.StartsWith("# branch.head ", StringComparison.Ordinal))
                    {
                        var h = t[14..];
                        if (h == "(detached)") detached = true; else branch = h;
                    }
                    else if (t.StartsWith("# branch.upstream ", StringComparison.Ordinal)) upstream = t[18..];
                    else if (t.StartsWith("# branch.ab ", StringComparison.Ordinal))
                    {
                        var ab = t[12..].Split(' ');
                        ahead = int.Parse(ab[0].TrimStart('+'), CultureInfo.InvariantCulture);
                        behind = int.Parse(ab[1].TrimStart('-'), CultureInfo.InvariantCulture);
                    }
                    break;
                case '1':
                    {
                        var f = t.Split(' ', 9);
                        entries.Add(new StatusEntry(f[8], null, Xy(f[1][0]), Xy(f[1][1]), false, false));
                        break;
                    }
                case '2':
                    {
                        var f = t.Split(' ', 10);
                        var orig = i + 1 < tokens.Length ? tokens[++i] : null;
                        entries.Add(new StatusEntry(f[9], orig, Xy(f[1][0]), Xy(f[1][1]), false, false));
                        break;
                    }
                case 'u':
                    {
                        var f = t.Split(' ', 11);
                        entries.Add(new StatusEntry(f[10], null, f[1][0], f[1][1], false, true));
                        break;
                    }
                case '?':
                    entries.Add(new StatusEntry(t[2..], null, '?', '?', true, false));
                    break;
                case '!':
                    entries.Add(new StatusEntry(t[2..], null, '!', '!', false, false));
                    break;
            }
        }

        return new GitStatus(branch, upstream, ahead, behind, detached, entries);
    }

    private static char Xy(char c) => c == '.' ? ' ' : c;

    /// <summary>Splits <c>%D</c> output (needs <c>--decorate=full</c>) into labelled refs.</summary>
    public static IReadOnlyList<RefLabel> ParseRefs(string decorations)
    {
        var list = new List<RefLabel>();
        if (string.IsNullOrWhiteSpace(decorations)) return list;
        foreach (var raw in decorations.Split(", ", StringSplitOptions.RemoveEmptyEntries))
        {
            var r = raw.Trim();
            if (r.StartsWith("HEAD -> ", StringComparison.Ordinal))
            {
                list.Add(new RefLabel("HEAD", RefKind.Head));
                r = r[8..];
            }
            else if (r == "HEAD") { list.Add(new RefLabel("HEAD", RefKind.Head)); continue; }

            if (r.StartsWith("tag: ", StringComparison.Ordinal)) r = r[5..];
            if (r.StartsWith("refs/heads/", StringComparison.Ordinal)) list.Add(new RefLabel(r[11..], RefKind.LocalBranch));
            else if (r.StartsWith("refs/remotes/", StringComparison.Ordinal))
            {
                if (!r.EndsWith("/HEAD", StringComparison.Ordinal)) list.Add(new RefLabel(r[13..], RefKind.RemoteBranch));
            }
            else if (r.StartsWith("refs/tags/", StringComparison.Ordinal)) list.Add(new RefLabel(r[10..], RefKind.Tag));
        }

        return list;
    }

    public static Commit ParseCommitFields(string[] f) => new(
        f[0], f[1],
        f[2].Length == 0 ? [] : f[2].Split(' '),
        f[3], f[4],
        DateTimeOffset.Parse(f[5], CultureInfo.InvariantCulture),
        f[7], ParseRefs(f[6]));

    /// <summary>Output of <c>git log --format=RS + CommitFormat</c>.</summary>
    public static IReadOnlyList<Commit> ParseLog(string text)
    {
        var list = new List<Commit>();
        foreach (var rec in text.Split(RecordSep, StringSplitOptions.RemoveEmptyEntries))
        {
            var f = rec.Trim('\n').Split(FieldSep);
            if (f.Length >= 8) list.Add(ParseCommitFields(f));
        }

        return list;
    }

    /// <summary>Output of <c>git for-each-ref --format=%(refname)US%(HEAD)US%(objectname)US%(upstream:short)US%(upstream:track)</c>.</summary>
    public static IReadOnlyList<Branch> ParseBranches(string text)
    {
        var list = new List<Branch>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.Split(FieldSep);
            if (f.Length < 5) continue;
            bool remote;
            string name;
            if (f[0].StartsWith("refs/heads/", StringComparison.Ordinal)) { remote = false; name = f[0][11..]; }
            else if (f[0].StartsWith("refs/remotes/", StringComparison.Ordinal)) { remote = true; name = f[0][13..]; }
            else continue;
            if (name.EndsWith("/HEAD", StringComparison.Ordinal)) continue;
            var (ahead, behind) = ParseTrack(f[4]);
            list.Add(new Branch(name, remote, f[1] == "*", f[2], f[3].Length == 0 ? null : f[3], ahead, behind));
        }

        return list;
    }

    /// <summary>"[ahead 1, behind 2]", "[ahead 1]", "[gone]" or "".</summary>
    public static (int Ahead, int Behind) ParseTrack(string track)
    {
        int ahead = 0, behind = 0;
        foreach (var part in track.Trim('[', ']').Split(", ", StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("ahead ", StringComparison.Ordinal)) ahead = int.Parse(part[6..], CultureInfo.InvariantCulture);
            else if (part.StartsWith("behind ", StringComparison.Ordinal)) behind = int.Parse(part[7..], CultureInfo.InvariantCulture);
        }

        return (ahead, behind);
    }

    /// <summary>Output of <c>for-each-ref --format=%(refname:short)US%(objectname)US%(*objectname)</c>: the peeled sha wins.</summary>
    public static IReadOnlyList<Tag> ParseTags(string text)
    {
        var list = new List<Tag>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.Split(FieldSep);
            if (f.Length < 2) continue;
            list.Add(new Tag(f[0], f.Length > 2 && f[2].Length > 0 ? f[2] : f[1]));
        }

        return list;
    }

    /// <summary>Output of <c>git remote -v</c>: the fetch URLs.</summary>
    public static IReadOnlyList<Remote> ParseRemotes(string text)
    {
        var list = new List<Remote>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.EndsWith("(fetch)", StringComparison.Ordinal)) continue;
            var tab = line.IndexOf('\t');
            if (tab < 0) continue;
            list.Add(new Remote(line[..tab], line[(tab + 1)..^"(fetch)".Length].Trim()));
        }

        return list;
    }

    public static IReadOnlyList<Worktree> ParseWorktrees(string text)
    {
        var list = new List<Worktree>();
        string? path = null, head = null, branch = null;
        bool bare = false, detached = false, locked = false, prunable = false;

        void Flush()
        {
            if (path is not null)
                list.Add(new Worktree(path, head, branch, list.Count == 0, bare, detached, locked, prunable));
            path = head = branch = null;
            bare = detached = locked = prunable = false;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) { Flush(); continue; }
            if (line.StartsWith("worktree ", StringComparison.Ordinal)) { Flush(); path = line[9..]; }
            else if (line.StartsWith("HEAD ", StringComparison.Ordinal)) head = line[5..];
            else if (line.StartsWith("branch ", StringComparison.Ordinal))
                branch = line[7..].StartsWith("refs/heads/", StringComparison.Ordinal) ? line[18..] : line[7..];
            else if (line == "bare") bare = true;
            else if (line == "detached") detached = true;
            else if (line.StartsWith("locked", StringComparison.Ordinal)) locked = true;
            else if (line.StartsWith("prunable", StringComparison.Ordinal)) prunable = true;
        }

        Flush();
        return list;
    }

    /// <summary>Output of <c>git stash list --format=%gd US %gs</c>.</summary>
    public static IReadOnlyList<Stash> ParseStashes(string text)
    {
        var list = new List<Stash>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.Split(FieldSep, 2);
            var open = f[0].IndexOf('{');
            var close = f[0].IndexOf('}');
            if (open < 0 || close < open) continue;
            list.Add(new Stash(int.Parse(f[0][(open + 1)..close], CultureInfo.InvariantCulture), f[0], f.Length > 1 ? f[1] : ""));
        }

        return list;
    }

    /// <summary>Output of <c>git submodule status</c>: "[ -+U]sha path (describe)".</summary>
    public static IReadOnlyList<Submodule> ParseSubmodules(string text)
    {
        var list = new List<Submodule>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length < 3) continue;
            var state = line[0];
            var rest = line[1..];
            var sp = rest.IndexOf(' ');
            if (sp < 0) continue;
            var path = rest[(sp + 1)..];
            if (path.EndsWith(')') && path.LastIndexOf(" (", StringComparison.Ordinal) is var d and > 0) path = path[..d];
            list.Add(new Submodule(path, rest[..sp], state));
        }

        return list;
    }
}
