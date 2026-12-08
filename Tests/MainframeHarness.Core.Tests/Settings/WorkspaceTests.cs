using MainframeHarness.Core.Settings;

namespace MainframeHarness.Core.Tests.Settings;

public class WorkspaceTests
{
    private static string WriteTemp(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"harness-settings-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void SettingsWrittenBeforeWorkspacesBecomeTheFirstOne()
    {
        var path = WriteTemp("""{"roots":["/a/work"],"projects":["/a/one"]}""");
        try
        {
            var settings = HarnessSettings.Load(path);
            var workspace = Assert.Single(settings.Workspaces);
            Assert.Equal(HarnessSettings.DefaultWorkspaceName, workspace.Name);
            Assert.Equal(["/a/one"], workspace.Folders);
            Assert.Equal(["/a/work"], workspace.Roots); // the app expands these into folders on the next run
            Assert.Empty(settings.Roots);
            Assert.Empty(settings.Projects);
            Assert.Same(workspace, settings.Current);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void CurrentFallsBackToTheFirstWorkspace()
    {
        var settings = new HarnessSettings
        {
            Workspaces = [new Workspace { Name = "Work" }, new Workspace { Name = "Personal" }],
            CurrentWorkspace = "Personal",
        };
        Assert.Equal("Personal", settings.Current.Name);

        settings.CurrentWorkspace = "Deleted";
        Assert.Equal("Work", settings.Current.Name);
    }

    [Fact]
    public void ThereIsAlwaysAWorkspace()
    {
        var settings = new HarnessSettings();
        Assert.Equal(HarnessSettings.DefaultWorkspaceName, settings.Current.Name);
        Assert.Single(settings.Workspaces);
    }

    [Fact]
    public void WorkspacesSurviveASaveAndLoad()
    {
        var path = WriteTemp("{}");
        try
        {
            new HarnessSettings
            {
                Workspaces = [new Workspace { Name = "Work", Roots = ["/a/work"] }, new Workspace { Name = "Personal", Folders = ["/a/toy"] }],
                CurrentWorkspace = "Personal",
            }.Save(path);

            var loaded = HarnessSettings.Load(path);
            Assert.Equal(["Work", "Personal"], loaded.Workspaces.Select(w => w.Name));
            Assert.Equal("Personal", loaded.Current.Name);
            Assert.Equal(["/a/toy"], loaded.Current.Folders);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
