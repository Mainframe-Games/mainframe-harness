using System.Text.RegularExpressions;

namespace MainframeHarness.Core.Git;

public static partial class GitHubUrls
{
    [GeneratedRegex(@"^(?:[^@/\s]+@)?(?<host>[^:/\s]{2,}):(?!//)(?<path>.+)$")]
    private static partial Regex Scp();

    private static readonly string[] Schemes = ["http", "https", "ssh", "git", "git+ssh", "ssh+git"];

    /// <summary>The https web page of a remote URL (any host, best effort), or null when it cannot be told.</summary>
    public static string? ToWebUrl(string remoteUrl)
    {
        var url = remoteUrl.Trim();
        string host, path;
        if (url.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !Schemes.Contains(uri.Scheme) || uri.Host.Length == 0) return null;
            host = uri.Host;
            path = uri.AbsolutePath;
        }
        else
        {
            var m = Scp().Match(url);
            if (!m.Success) return null;
            host = m.Groups["host"].Value;
            path = m.Groups["path"].Value;
        }

        path = path.Trim('/');
        if (path.EndsWith(".git", StringComparison.Ordinal)) path = path[..^4];
        return path.Length == 0 ? null : $"https://{host}/{path}";
    }

    public static string CommitUrl(string webUrl, string sha) => $"{webUrl.TrimEnd('/')}/commit/{sha}";

    public static string BranchUrl(string webUrl, string branch) =>
        $"{webUrl.TrimEnd('/')}/tree/{string.Join('/', branch.Split('/').Select(Uri.EscapeDataString))}";
}
