using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Git;

/// <summary>The outcome of a git or gh command that changes something.</summary>
public sealed record GitResult(bool Success, string Output, string Error, string CommandLine)
{
    /// <summary>Stderr when there is any, else stdout: what to show when the command failed.</summary>
    public string Message => string.IsNullOrWhiteSpace(Error) ? Output.Trim() : Error.Trim();

    public static GitResult From(ProcessResult r) => new(r.Success, r.StdOut, r.StdErr, r.CommandLine);
}

public sealed record StatusEntry(string Path, string? OrigPath, char Index, char WorkTree, bool IsUntracked, bool IsConflicted)
{
    public bool IsIgnored => Index == '!';

    /// <summary>Has a change in the index (conflicts are not staged).</summary>
    public bool IsStaged => !IsUntracked && !IsConflicted && Index is not (' ' or '!' or '?');

    /// <summary>Has a change in the work tree (untracked and conflicted files count).</summary>
    public bool IsUnstaged => IsUntracked || IsConflicted || WorkTree is not (' ' or '!');
}

public sealed record GitStatus(string? Branch, string? Upstream, int Ahead, int Behind, bool IsDetached, IReadOnlyList<StatusEntry> Entries);

public enum RefKind { Head, LocalBranch, RemoteBranch, Tag }

public sealed record RefLabel(string Name, RefKind Kind);

public sealed record Commit(string Sha, string ShortSha, IReadOnlyList<string> Parents, string AuthorName, string AuthorEmail,
    DateTimeOffset AuthorDate, string Subject, IReadOnlyList<RefLabel> Refs);

public sealed record Branch(string Name, bool IsRemote, bool IsHead, string Sha, string? Upstream, int Ahead, int Behind);

public sealed record Tag(string Name, string Sha);

public sealed record Remote(string Name, string Url);

public sealed record Worktree(string Path, string? Head, string? Branch, bool IsMain, bool IsBare, bool IsDetached, bool IsLocked, bool IsPrunable);

public sealed record Stash(int Index, string Name, string Message);

/// <summary><paramref name="State"/>: ' ' in sync, '-' not initialised, '+' checked out at another commit, 'U' conflicts.</summary>
public sealed record Submodule(string Path, string Sha, char State);

public enum DiffLineKind { Context, Add, Remove, NoNewline }

public sealed record DiffLine(DiffLineKind Kind, string Text, int? OldLine, int? NewLine);

public sealed record Hunk(string Header, int OldStart, int OldCount, int NewStart, int NewCount, IReadOnlyList<DiffLine> Lines);

/// <summary><paramref name="Status"/> is 'M', 'A', 'D' or 'R'. <paramref name="HeaderText"/> is the lines from
/// <c>diff --git</c> up to the first hunk, ending in a newline: what a patch for one hunk starts with.</summary>
public sealed record FileDiff(string Path, string? OldPath, char Status, bool IsBinary, IReadOnlyList<Hunk> Hunks, string HeaderText);

public sealed record CommitDetail(Commit Commit, string Body, IReadOnlyList<FileDiff> Files);
