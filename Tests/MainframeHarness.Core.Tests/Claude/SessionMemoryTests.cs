using MainframeHarness.Core.Claude;

namespace MainframeHarness.Core.Tests.Claude;

public class SessionMemoryTests
{
    [Fact]
    public void MemoryFiles()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(dir, "b.md"), "x");
        File.WriteAllText(Path.Combine(dir, "a.md"), "x");
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");
        Assert.Equal(["a.md", "b.md"], SessionMemory.Files(dir));
        Assert.Empty(SessionMemory.Files(Path.Combine(dir, "nope")));
        Assert.Empty(SessionMemory.Files(""));
    }
}
