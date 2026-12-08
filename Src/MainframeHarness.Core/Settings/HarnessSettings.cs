using System.Text.Json;
using System.Text.Json.Serialization;

namespace MainframeHarness.Core.Settings;

/// <summary>The harness's own settings, stored as JSON in <see cref="DefaultPath"/>.</summary>
public sealed class HarnessSettings
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>~/.mainframe/harness/settings.json</summary>
    public static string DefaultPath => Path.Combine(Home, ".mainframe", "harness", "settings.json");

    /// <summary>Folders whose child repositories are listed (File > Add Projects Folder). None by default.</summary>
    public List<string> Roots { get; set; } = [];

    /// <summary>Folders opened one by one (File > Open Folder), Git repositories or not.</summary>
    public List<string> Projects { get; set; } = [];

    public List<string> HiddenProjects { get; set; } = [];
    /// <summary>Pinned project paths, in display order.</summary>
    public List<string> PinnedProjects { get; set; } = [];
    public string? LastProject { get; set; }
    public string PermissionMode { get; set; } = "auto";

    /// <summary>Bypass permissions is offered (--allow-dangerously-skip-permissions) unless the user opts out.</summary>
    public bool AllowBypassPermissions { get; set; } = true;

    /// <summary>Panel sizes in dp by split name (sidebar, side, refs, detail, cdleft).</summary>
    public Dictionary<string, float> PanelSizes { get; set; } = [];

    /// <summary>The model id the CLI last reported for each choice ("" = default, "opus", …), so the picker can name it.</summary>
    public Dictionary<string, string> ResolvedModels { get; set; } = [];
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
            loaded.Projects ??= [];
            loaded.HiddenProjects ??= [];
            loaded.PinnedProjects ??= [];
            loaded.OpenSessions ??= [];
            loaded.PermissionMode ??= "auto";
            loaded.PanelSizes ??= [];
            loaded.ResolvedModels ??= [];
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
