namespace MainframeHarness.Core.Settings;

/// <summary>
/// One entry of <see cref="HarnessSettings.OpenSessions"/>: "id" for a Claude session in the project folder,
/// "id\tfolder" for one in a worktree, and "codex:" before the id of a ChatGPT one.
/// </summary>
public sealed record SavedTab(string Id, string? Folder, bool IsCodex)
{
    private const string Codex = "codex:";

    public static SavedTab Parse(string entry)
    {
        var tab = entry.IndexOf('\t', StringComparison.Ordinal);
        var id = tab < 0 ? entry : entry[..tab];
        var codex = id.StartsWith(Codex, StringComparison.Ordinal);
        return new SavedTab(codex ? id[Codex.Length..] : id, tab < 0 ? null : entry[(tab + 1)..], codex);
    }

    public override string ToString() => (IsCodex ? Codex : "") + Id + (Folder is null ? "" : "\t" + Folder);
}
