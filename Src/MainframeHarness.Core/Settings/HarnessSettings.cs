using System.Text.Json;
using System.Text.Json.Serialization;

namespace MainframeHarness.Core.Settings;

/// <summary>The harness's own settings, stored as JSON in <see cref="DefaultPath"/>.</summary>
public sealed class HarnessSettings
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>~/.mainframe/harness/settings.json</summary>
    public static string DefaultPath => Path.Combine(Home, ".mainframe", "harness", "settings.json");

    public List<string> Roots { get; set; } = [Path.Combine(Home, "mainframe")];
    public List<string> HiddenProjects { get; set; } = [];
    /// <summary>Pinned project paths, in display order.</summary>
    public List<string> PinnedProjects { get; set; } = [];
    public string? LastProject { get; set; }
    public string PermissionMode { get; set; } = "acceptEdits";
    public string? Model { get; set; }
    public int WindowWidth { get; set; } = 1280;
    public int WindowHeight { get; set; } = 800;
    /// <summary>Project path to the Claude session ids open in it.</summary>
    public Dictionary<string, List<string>> OpenSessions { get; set; } = [];

    /// <summary>Reads the file; a missing, empty or corrupt file gives the defaults. Never throws.</summary>
    public static HarnessSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new HarnessSettings();
            var loaded = JsonSerializer.Deserialize(File.ReadAllText(path), HarnessSettingsContext.Default.HarnessSettings);
            if (loaded is null)
                return new HarnessSettings();
            loaded.Roots ??= [];
            loaded.HiddenProjects ??= [];
            loaded.PinnedProjects ??= [];
            loaded.OpenSessions ??= [];
            loaded.PermissionMode ??= "acceptEdits";
            return loaded;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new HarnessSettings();
        }
    }

    /// <summary>Writes a temp file next to <paramref name="path"/> and moves it over, so a crash never leaves half a file.</summary>
    public void Save(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this, HarnessSettingsContext.Default.HarnessSettings));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(HarnessSettings))]
internal sealed partial class HarnessSettingsContext : JsonSerializerContext;
