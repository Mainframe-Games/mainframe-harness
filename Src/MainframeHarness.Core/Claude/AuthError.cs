namespace MainframeHarness.Core.Claude;

/// <summary>Tells a turn that failed because the CLI's login ran out from every other error.</summary>
public static class AuthError
{
    /// <summary>The command that signs the CLI in again; the session picks the new login up on its next turn.</summary>
    public const string LoginCommand = "claude auth login";

    /// <summary>The same for a ChatGPT session.</summary>
    public const string CodexLoginCommand = "codex login";

    /// <summary>What <see cref="Codex.CodexSession"/> puts before the error of a turn Codex calls unauthorized.</summary>
    internal const string CodexPhrase = "Codex is not logged in";

    // shortcut: matched on the CLI's wording, which has no error code in stream-json; add a phrase when it changes.
    private static readonly string[] Phrases = ["Failed to authenticate", "OAuth session expired", "OAuth token has expired", "Please run /login", CodexPhrase];

    public static bool Is(string text) => Phrases.Any(p => text.Contains(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// True for an authentication error that is still current: no turn has ended after it. A result row comes before
    /// its own turn's error, so a later one means a later turn, and that turn shows its own error if the login is still out.
    /// </summary>
    public static bool NeedsLogin(IReadOnlyList<TranscriptItem> items, int index)
    {
        if (items[index] is not { Kind: TranscriptKind.Error } item || !Is(item.Text))
            return false;
        for (var i = index + 1; i < items.Count; i++)
            if (items[i].Kind == TranscriptKind.Result)
                return false;
        return true;
    }
}
