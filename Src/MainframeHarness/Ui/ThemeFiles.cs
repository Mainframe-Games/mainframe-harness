using MainframeEngine;
using MainframeHarness.Core.Settings;

namespace MainframeHarness.Ui;

/// <summary>
/// Keeps the generated <c>theme.rcss</c> beside every copy of <c>harness.rcss</c> the UI could load: the
/// <c>Assets</c> next to the app, and, in Debug, the source <c>Assets</c> the engine loads from first and
/// hot-reloads. The sheet has to sit next to <c>main.rml</c> because that is where its <c>&lt;link&gt;</c> resolves.
/// </summary>
internal static class ThemeFiles
{
    private const string BaseSheet = "harness.rcss";

    /// <summary>The folders that hold <c>harness.rcss</c>, in the order the UI looks for it.</summary>
    private static List<string> Folders()
    {
        List<string> candidates = [];
        foreach (var assets in UiServerOptions.SourceDirectoriesOf(typeof(HarnessApp).Assembly))
            candidates.Add(Path.Combine(assets, "Harness"));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "Assets", "Harness"));
        candidates.Add(Path.Combine(Directory.GetCurrentDirectory(), "Assets", "Harness"));
        List<string> found = [];
        foreach (var dir in candidates)
        {
            var full = Path.GetFullPath(dir);
            if (!found.Contains(full, StringComparer.Ordinal) && File.Exists(Path.Combine(full, BaseSheet)))
                found.Add(full);
        }

        return found;
    }

    /// <summary>
    /// Writes the sheet for <paramref name="theme"/> and <paramref name="font"/> wherever it is missing or out of date. True when a file changed,
    /// so the caller knows a style sheet reload is worth it. Never throws: a read-only folder leaves the default look.
    /// </summary>
    public static bool Write(Theme theme, UiFont font, out string? error)
    {
        error = null;
        var folders = Folders();
        if (folders.Count == 0)
        {
            error = $"{BaseSheet} not found: the theme cannot be applied";
            return false;
        }

        var changed = false;
        try
        {
            var css = ThemeCss.Generate(File.ReadAllText(Path.Combine(folders[0], BaseSheet)), theme, font);
            foreach (var folder in folders)
            {
                var path = Path.Combine(folder, ThemeCss.FileName);
                if (File.Exists(path) && string.Equals(File.ReadAllText(path), css, StringComparison.Ordinal))
                    continue;
                File.WriteAllText(path, css);
                changed = true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = $"Theme not written: {e.Message}";
        }

        return changed;
    }
}
