using System.Text.RegularExpressions;
using MainframeHarness.Core.Docs;

namespace MainframeHarness.Core.Workflow;

/// <summary>An open proposal: a file in the proposals folder whose status is not closed.</summary>
public sealed record Proposal(string Title, string Path, string Status);

/// <summary>A project's <c>.agents/workflow.md</c>: settings, gates and the proposals still open.</summary>
public sealed record WorkflowInfo(
    IReadOnlyDictionary<string, string> Settings,
    IReadOnlyList<string> Gates,
    IReadOnlyList<Proposal> Proposals,
    string? StatePath,
    string? MilestonesPath)
{
    private static readonly string[] ClosedStatuses = ["accepted", "shipped", "done", "superseded"];

    /// <summary>The workflow of <paramref name="projectPath"/>, or null when it has no <c>.agents/workflow.md</c>.</summary>
    public static WorkflowInfo? Load(string projectPath)
    {
        var file = Path.Combine(projectPath, ".agents", "workflow.md");
        if (!File.Exists(file))
            return null;
        var lines = FrontMatter.SplitLines(File.ReadAllText(file));
        var settings = FrontMatter.Parse(lines, out var body);
        return new WorkflowInfo(settings, ParseGates(lines.Skip(body)), ReadProposals(projectPath, settings),
            Existing(projectPath, settings, "state"), Existing(projectPath, settings, "milestones"));
    }

    /// <summary>The backticked command of each <c>- `cmd`</c> bullet under <c>## Gates</c>.</summary>
    internal static List<string> ParseGates(IEnumerable<string> lines)
    {
        var gates = new List<string>();
        var inGates = false;
        foreach (var line in lines)
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
                inGates = line[3..].Trim().Equals("Gates", StringComparison.OrdinalIgnoreCase);
            else if (inGates && Regex.Match(line, @"^\s*-\s+`([^`]+)`") is { Success: true } m)
                gates.Add(m.Groups[1].Value);
        }

        return gates;
    }

    private static string? Existing(string project, Dictionary<string, string> settings, string key)
    {
        if (!settings.TryGetValue(key, out var rel) || rel.Length == 0)
            return null;
        var path = Path.GetFullPath(Path.Combine(project, rel));
        return File.Exists(path) ? path : null;
    }

    private static List<Proposal> ReadProposals(string project, Dictionary<string, string> settings)
    {
        var result = new List<Proposal>();
        if (!settings.TryGetValue("proposals", out var rel) || rel.Length == 0)
            return result;
        var dir = Path.GetFullPath(Path.Combine(project, rel));
        if (!Directory.Exists(dir))
            return result;
        foreach (var path in Directory.EnumerateFiles(dir, "*.md").OrderBy(p => p, StringComparer.Ordinal))
        {
            var status = ReadStatus(path);
            if (IsClosed(status))
                continue;
            var title = ProjectDocs.ReadTitle(path) ?? Path.GetFileNameWithoutExtension(path);
            if (title.StartsWith("Proposal:", StringComparison.OrdinalIgnoreCase))
                title = title["Proposal:".Length..].Trim();
            result.Add(new Proposal(title, path, status));
        }

        return result;
    }

    /// <summary>The text after <c>**Status:**</c> up to the next <c> · </c>, from the first 40 lines; empty when absent.</summary>
    internal static string ReadStatus(string path)
    {
        try
        {
            var lines = File.ReadLines(path).Take(40).ToList();
            for (var i = 0; i < lines.Count; i++)
            {
                var at = lines[i].IndexOf("**Status:**", StringComparison.OrdinalIgnoreCase);
                if (at < 0)
                    continue;
                var rest = lines[i][(at + "**Status:**".Length)..];
                if (rest.Trim().Length == 0 && i + 1 < lines.Count)
                    rest = lines[i + 1];
                var dot = rest.IndexOf(" · ", StringComparison.Ordinal);
                if (dot >= 0)
                    rest = rest[..dot];
                return rest.Trim().TrimEnd('·').Trim();
            }
        }
        catch (IOException) { }

        return "";
    }

    internal static bool IsClosed(string status)
    {
        if (status.StartsWith('✅')) // the green check mark means done
            return true;
        var word = status.TrimStart(status.TakeWhile(c => !char.IsLetter(c)).ToArray());
        return ClosedStatuses.Any(s => word.StartsWith(s, StringComparison.OrdinalIgnoreCase));
    }
}
