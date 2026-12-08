namespace MainframeHarness;

/// <summary>Command-line options. The screenshot flags drive README images and checks without a person.</summary>
public sealed record HarnessOptions
{
    public string? Project { get; init; }
    public string? ScreenshotPath { get; init; }
    public int ScreenshotFrame { get; init; } = 90;
    public int Width { get; init; } = 1440;
    public int Height { get; init; } = 900;
    public string? Tab { get; init; }
    public string? View { get; init; }
    public bool Hidden { get; init; }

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
                case "--tab": o = o with { Tab = Next() }; break;
                case "--view": o = o with { View = Next() }; break;
                case "--hidden": o = o with { Hidden = true }; break;
                case "--size":
                    var parts = Next().Split('x');
                    o = o with { Width = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), Height = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) };
                    break;
            }
        }

        return o;
    }
}
