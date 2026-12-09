namespace MainframeHarness.Core.Settings;

/// <summary>
/// A dark palette for the harness window. A theme is not a stylesheet: it is a replacement for every surface and
/// accent colour <c>harness.rcss</c> uses, which <see cref="ThemeCss"/> substitutes into a sheet loaded over it. The
/// status hues (amber for needs-you, green for ok, red for error) are not in a theme, so they read the same in all of
/// them, and no theme's accent uses one.
/// </summary>
/// <param name="Id">Stored in settings.</param>
/// <param name="Name">Shown in Settings.</param>
/// <param name="Description">One line under the name.</param>
/// <param name="Colors">The colour of <c>harness.rcss</c> (lower-case <c>#rrggbb</c>) to this theme's.</param>
public sealed record Theme(string Id, string Name, string Description, IReadOnlyDictionary<string, string> Colors);

/// <summary>The themes Settings offers. <see cref="Mainframe"/> is the look the harness shipped with.</summary>
public static class Themes
{
    /// <summary>
    /// The themed colours of <c>harness.rcss</c>, in one fixed order: the surface ramp darkest to lightest, then the
    /// accent. Every theme gives a value for each, in this order, so none can drift out of step.
    /// </summary>
    private static readonly string[] Keys =
    [
        // Surfaces and text, darkest to lightest.
        "#121418", "#17191e", "#1a1c22", "#1b1d23", "#1e2128", "#262931", "#2c3039", "#343947",
        "#4b5263", "#5b6170", "#6b7280", "#9aa1b0", "#c9cedb", "#d4d4d4", "#d7dae0", "#e6e8ee",
        // Accent: selection, primary, focus, highlight, hover border, link, selected row, badge, badge text,
        // stage text, selected-project text, the decorative violet.
        "#1d4ed8", "#2563eb", "#3b82f6", "#38bdf8", "#60a5fa", "#7aa2ee",
        "#1e3a8a", "#0c4a6e", "#bae6fd", "#bfdbfe", "#dbeafe", "#c4b5fd",
    ];

    /// <summary>The look the harness shipped with: slate-blue surfaces, a blue accent. Substitutes nothing.</summary>
    public static Theme Mainframe { get; } = new("mainframe", "Mainframe", "Slate blue, the Mainframe editor's palette",
        new Dictionary<string, string>(StringComparer.Ordinal));

    public static Theme Graphite { get; } = Of("graphite", "Graphite", "Neutral grey, no colour cast, a monochrome accent",
    [
        "#0e0e0e", "#141414", "#171717", "#191919", "#1d1d1d", "#262626", "#2e2e2e", "#383838",
        "#4d4d4d", "#5c5c5c", "#6e6e6e", "#a1a1a1", "#cfcfcf", "#d4d4d4", "#dadada", "#e9e9e9",
        "#454545", "#525252", "#e5e5e5", "#e5e5e5", "#9a9a9a", "#ffffff",
        "#333333", "#2e2e2e", "#d4d4d4", "#cfcfcf", "#cfcfcf", "#bdbdbd",
    ]);

    public static Theme Orchid { get; } = Of("orchid", "Orchid", "Ink purple surfaces, a violet accent",
    [
        "#100d16", "#15121c", "#191523", "#1b1726", "#1f1a2b", "#292338", "#332a47", "#3d3354",
        "#564a70", "#655884", "#786a99", "#a79bc0", "#d2cae3", "#d8d2e4", "#dcd6e8", "#ece8f5",
        "#6d28d9", "#7c3aed", "#8b5cf6", "#a78bfa", "#a78bfa", "#c4b5fd",
        "#4c1d95", "#3b0764", "#e9d5ff", "#ddd6fe", "#ede9fe", "#f0abfc",
    ]);

    public static Theme Lagoon { get; } = Of("lagoon", "Lagoon", "Deep teal surfaces, a cyan-green accent",
    [
        "#0a1416", "#0f1719", "#121c1f", "#131f22", "#152226", "#1d2e32", "#273b40", "#2f474d",
        "#456268", "#54737a", "#63858c", "#93aeb4", "#c6d9dc", "#cfdee0", "#d4e2e4", "#e4eff0",
        "#0d7a74", "#0f8e86", "#14b8a6", "#2dd4bf", "#5eead4", "#7dd3c8",
        "#0b4f4c", "#0b3f44", "#99f6e4", "#ccfbf1", "#ccfbf1", "#a5b4fc",
    ]);

    public static Theme Cyberpunk { get; } = Of("cyberpunk", "Cyberpunk", "Black with a purple cast, neon magenta and cyan",
    [
        "#06060a", "#0a0a11", "#0d0d16", "#0f0f19", "#13131f", "#1c1c2d", "#2a2a42", "#35354f",
        "#4e4e6e", "#5e5e82", "#727296", "#a0a0c4", "#d2d2ec", "#dadaf0", "#dedef2", "#ececff",
        "#a21caf", "#c026d3", "#e879f9", "#22d3ee", "#67e8f9", "#f0abfc",
        "#581c87", "#164e63", "#a5f3fc", "#f5d0fe", "#fae8ff", "#818cf8",
    ]);

    /// <summary>The themes Settings offers, in the order it shows them.</summary>
    public static IReadOnlyList<Theme> All { get; } = [Mainframe, Graphite, Orchid, Lagoon, Cyberpunk];

    /// <summary>The theme an id names; <see cref="Mainframe"/> for an id no longer offered.</summary>
    public static Theme ById(string? id) =>
        All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Mainframe;

    /// <summary>The colours a theme replaces, for a test that no theme leaves one out.</summary>
    public static IReadOnlyList<string> ThemedColors => Keys;

    private static Theme Of(string id, string name, string description, string[] values)
    {
        if (values.Length != Keys.Length)
            throw new ArgumentException($"Theme {id} gives {values.Length} colours for {Keys.Length}", nameof(values));
        var map = new Dictionary<string, string>(Keys.Length, StringComparer.Ordinal);
        for (var i = 0; i < Keys.Length; i++)
            map[Keys[i]] = values[i];
        return new Theme(id, name, description, map);
    }
}
