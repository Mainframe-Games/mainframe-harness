using System.Text.Json;
using System.Text.Json.Serialization;

namespace MainframeHarness.Core.Settings;

/// <summary>
/// A named set of project folders: work and personal stay apart, and the sidebar shows one workspace at a time.
/// </summary>
public sealed class Workspace
{
    public string Name { get; set; } = "";

    /// <summary>The projects in the workspace, one folder each, in the order they were added.</summary>
    public List<string> Folders { get; set; } = [];

    /// <summary>
    /// Folders that used to be scanned for repositories. The app expands each into <see cref="Folders"/> once and
    /// clears this, so a workspace is only ever the folders its owner put in it.
    /// </summary>
    public List<string> Roots { get; set; } = [];
}

/// <summary>The harness's own settings, stored as JSON in <see cref="DefaultPath"/>.</summary>
public sealed class HarnessSettings
{
    public const string DefaultWorkspaceName = "Projects";

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>~/.mainframe/harness/settings.json</summary>
    public static string DefaultPath => Path.Combine(Home, ".mainframe", "harness", "settings.json");

    /// <summary>The workspaces, in the order they are offered. Always at least one after <see cref="Load"/>.</summary>
    public List<Workspace> Workspaces { get; set; } = [];

    /// <summary>The workspace in view; the first one when the name no longer exists.</summary>
    public string? CurrentWorkspace { get; set; }

    /// <summary>Settings written before workspaces existed; <see cref="Load"/> moves them into the first workspace.</summary>
    public List<string> Roots { get; set; } = [];

    /// <summary>Settings written before workspaces existed; <see cref="Load"/> moves them into the first workspace.</summary>
    public List<string> Projects { get; set; } = [];

    /// <summary>The workspace being shown. Never null: an empty list gets one named <see cref="DefaultWorkspaceName"/>.</summary>
    [JsonIgnore]
    public Workspace Current
    {
        get
        {
            if (Workspaces.Count == 0)
                Workspaces.Add(new Workspace { Name = DefaultWorkspaceName });
            return Workspaces.Find(w => w.Name == CurrentWorkspace) ?? Workspaces[0];
        }
    }

    public List<string> HiddenProjects { get; set; } = [];
    /// <summary>Pinned project paths, in display order.</summary>
    public List<string> PinnedProjects { get; set; } = [];
    public string? LastProject { get; set; }
    public string PermissionMode { get; set; } = "auto";

    /// <summary>The <see cref="Themes"/> id the window is painted with.</summary>
    public string Theme { get; set; } = Themes.Mainframe.Id;

    /// <summary>The <see cref="UiFonts"/> id of the text font.</summary>
    public string UiFont { get; set; } = UiFonts.Geist.Id;

    /// <summary>Bypass permissions is offered (--allow-dangerously-skip-permissions) unless the user opts out.</summary>
    public bool AllowBypassPermissions { get; set; } = true;

    /// <summary>Sessions are told about OpenUI and replies draw their ```openui blocks (docs/design/openui.md).</summary>
    public bool GenerativeUi { get; set; } = true;

    /// <summary>Panel sizes in dp by split name (sidebar, side, refs, detail, cdleft).</summary>
    public Dictionary<string, float> PanelSizes { get; set; } = [];

    /// <summary>The model id the CLI last reported for each choice ("" = default, "opus", …), so the picker can name it.</summary>
    public Dictionary<string, string> ResolvedModels { get; set; } = [];
    public string? Model { get; set; }

    /// <summary>
    /// The skills the CLI last reported. A session only names them once it starts, so they are kept here for the "/"
    /// menu to offer before the first message of the day.
    /// </summary>
    public List<string> Skills { get; set; } = [];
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
            loaded.Theme = Themes.ById(loaded.Theme).Id;
            loaded.PanelSizes ??= [];
            loaded.ResolvedModels ??= [];
            loaded.Workspaces ??= [];
            loaded.Workspaces.RemoveAll(w => w is null || string.IsNullOrWhiteSpace(w.Name));
            foreach (var w in loaded.Workspaces)
            {
                w.Roots ??= [];
                w.Folders ??= [];
            }

            // Written before workspaces existed: the folders already listed become the first workspace.
            if (loaded.Workspaces.Count == 0 && (loaded.Roots.Count > 0 || loaded.Projects.Count > 0))
                loaded.Workspaces.Add(new Workspace { Name = DefaultWorkspaceName, Roots = loaded.Roots, Folders = loaded.Projects });
            loaded.Roots = [];
            loaded.Projects = [];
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
