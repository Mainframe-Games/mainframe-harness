using MainframeEngine;
using MainframeHarness.Core.Settings;

namespace MainframeHarness.Ui;

/// <summary>
/// The window's theme. RCSS has no variables, so a theme is a palette substituted into <c>harness.rcss</c> and
/// written beside it as <c>theme.rcss</c> (<see cref="ThemeCss"/>, <see cref="ThemeFiles"/>), which <c>main.rml</c>
/// links second. Picking one in Settings re-reads the style sheets, so the window repaints without a restart.
/// </summary>
internal sealed partial class HarnessUi
{
    private void RegisterThemeActions(Action<string, Action<string?>> on) =>
        on("theme", arg => SetTheme(arg ?? Themes.Mainframe.Id));

    private void SetTheme(string id)
    {
        var theme = Themes.ById(id);
        _settings.Theme = theme.Id;
        SaveSettings();
        ApplyTheme(theme);
        RenderSettings();
    }

    private void ApplyTheme(Theme theme)
    {
        if (ThemeFiles.Write(theme, out var error))
            Layer?.Server?.Reload(this, UiReloadKind.StyleSheets);
        if (error is not null)
            SetStatus(error, error: true);
    }

    /// <summary>
    /// A Debug edit to <c>harness.rcss</c> reloads a <c>theme.rcss</c> generated from the old text, which would hide
    /// the edit: build it again from what was just saved.
    /// </summary>
    private void OnHotReloaded(string? path)
    {
        if (_settings.Theme == Themes.Mainframe.Id || path?.EndsWith(ThemeCss.FileName, StringComparison.Ordinal) == true)
            return;
        ApplyTheme(Themes.ById(_settings.Theme));
    }
}
