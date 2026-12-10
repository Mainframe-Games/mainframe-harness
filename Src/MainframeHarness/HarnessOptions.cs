namespace MainframeHarness;

/// <summary>Command-line options. The screenshot flags drive README images and checks without a person.</summary>
public sealed record HarnessOptions
{
    public string? Project { get; init; }
    public string? ScreenshotPath { get; init; }
    public int ScreenshotFrame { get; init; } = 90;

    /// <summary>With a screenshot: this many frames in a row from <see cref="ScreenshotFrame"/>, each 1/30 s apart
    /// (a fixed delta, so animations step evenly), saved as <c>name-000.png</c>, <c>name-001.png</c>… (README GIFs).</summary>
    public int Sequence { get; init; }
    public int Width { get; init; } = 1440;
    public int Height { get; init; } = 900;
    public string? Tab { get; init; }

    /// <summary>The UI's scale (1 = normal): larger pictures of small things, such as the robot's GIFs.</summary>
    public float UiScale { get; init; } = 1f;
    public string? View { get; init; }
    public bool Hidden { get; init; }

    /// <summary>A doc to open at start, relative to the project (README shots).</summary>
    public string? Doc { get; init; }

    /// <summary>Show the newest stored Claude Code session's transcript at start (history only; nothing is sent).</summary>
    public bool LatestSession { get; init; }

    /// <summary>A stored session file (Claude Code's .jsonl) opened as a new session's history at start, without
    /// starting claude (screenshots and checks of the transcript).</summary>
    public string? Transcript { get; init; }

    /// <summary>A message sent to a new Claude Code session at start (end-to-end checks, README shots).</summary>
    public string? Send { get; init; }

    /// <summary>The model for every session this run opens, restored tabs included (overrides the saved one).</summary>
    public string? Model { get; init; }

    /// <summary>Only list these project names (README shots show public repositories only).</summary>
    public IReadOnlyList<string>? ShowProjects { get; init; }

    /// <summary>UI actions run at start, "name" or "name:arg" (screenshots of menus and panels).</summary>
    public IReadOnlyList<string> Actions { get; init; } = [];

    public static HarnessOptions Parse(string[] args)
    {
        var o = new HarnessOptions();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--project": o = o with { Project = Next() }; break;
                case "--screenshot": o = o with { ScreenshotPath = Path.GetFullPath(Next()) }; break;
                case "--frames": o = o with { ScreenshotFrame = int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture) }; break;
                case "--sequence": o = o with { Sequence = int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture) }; break;
                case "--ui-scale": o = o with { UiScale = float.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture) }; break;
                case "--tab": o = o with { Tab = Next() }; break;
                case "--view": o = o with { View = Next() }; break;
                case "--hidden": o = o with { Hidden = true }; break;
                case "--doc": o = o with { Doc = Next() }; break;
                case "--latest-session": o = o with { LatestSession = true }; break;
                case "--send": o = o with { Send = Next() }; break;
                case "--transcript": o = o with { Transcript = Path.GetFullPath(Next()) }; break;
                case "--model": o = o with { Model = Next() }; break;
                case "--action": o = o with { Actions = [.. o.Actions, Next()] }; break;
                case "--show-projects": o = o with { ShowProjects = Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) }; break;
                case "--size":
                    var parts = Next().Split('x');
                    o = o with { Width = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), Height = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) };
                    break;
            }
        }

        return o;
    }
}
