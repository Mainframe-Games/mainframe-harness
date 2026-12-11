namespace MainframeHarness.Core.Settings;

/// <summary>A text font the window can use: <see cref="Family"/> is its RmlUi family name.</summary>
public sealed record UiFont(string Id, string Name, string Family, string Description);

/// <summary>
/// The text fonts offered in Settings. <c>harness.rcss</c> is written in <see cref="Geist"/>; any other font is
/// substituted into the generated theme sheet (<see cref="ThemeCss"/>), so it applies without a restart.
/// </summary>
public static class UiFonts
{
    /// <summary>Bundled with the harness (Assets/Harness/fonts, SIL OFL 1.1). The default.</summary>
    public static readonly UiFont Geist = new("geist", "Geist", "Geist", "Wide and clear at small sizes.");

    /// <summary>Lato Latin, the engine's UI font, loaded by the engine package.</summary>
    public static readonly UiFont Lato = new("lato", "Lato", "LatoLatin", "The engine's font: lighter and more compact.");

    public static IReadOnlyList<UiFont> All { get; } = [Geist, Lato];

    /// <summary>The font with <paramref name="id"/>; <see cref="Geist"/> for an unknown or missing id.</summary>
    public static UiFont ById(string? id) => All.FirstOrDefault(f => f.Id == id) ?? Geist;
}
