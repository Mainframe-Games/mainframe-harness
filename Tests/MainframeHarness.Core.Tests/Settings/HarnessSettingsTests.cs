using MainframeHarness.Core.Settings;

namespace MainframeHarness.Core.Tests.Settings;

public sealed class HarnessSettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("harness-set").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void RoundTrips()
    {
        var path = Path.Combine(_dir, "sub", "settings.json");
        var s = new HarnessSettings { Model = "opus", LastProject = "/p", WindowWidth = 900, UiFont = UiFonts.Lato.Id };
        s.PinnedProjects.Add("/a");
        s.OpenSessions["/p"] = ["s1", "s2"];
        s.Save(path);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        var back = HarnessSettings.Load(path);
        Assert.Equal("opus", back.Model);
        Assert.Equal(900, back.WindowWidth);
        Assert.Equal(["/a"], back.PinnedProjects);
        Assert.Equal(["s1", "s2"], back.OpenSessions["/p"]);
        Assert.Equal("auto", back.PermissionMode);
        Assert.Equal(UiFonts.Lato, UiFonts.ById(back.UiFont));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("{\"roots\": 5}")]
    public void MissingOrCorruptGivesDefaults(string? content)
    {
        var path = Path.Combine(_dir, "s.json");
        if (content is not null) File.WriteAllText(path, content);
        var s = HarnessSettings.Load(path);
        Assert.Equal("auto", s.PermissionMode);
        Assert.True(s.AllowBypassPermissions);
        Assert.Equal(UiFonts.Geist, UiFonts.ById(s.UiFont));
        Assert.Empty(s.Roots);
        Assert.Empty(s.Projects);
        Assert.EndsWith(Path.Combine(".mainframe", "harness", "settings.json"), HarnessSettings.DefaultPath);
    }
}
