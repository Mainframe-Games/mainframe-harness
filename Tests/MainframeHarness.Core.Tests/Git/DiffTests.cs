using MainframeHarness.Core.Git;

namespace MainframeHarness.Core.Tests.Git;

public class DiffTests
{
    private const string Modified = """
        diff --git a/src/a.txt b/src/a.txt
        index 111..222 100644
        --- a/src/a.txt
        +++ b/src/a.txt
        @@ -1,4 +1,4 @@ intro
         one
        -two
        +TWO
         three
         four
        @@ -20,3 +20,4 @@
         x
         y
        +z
         w
        \ No newline at end of file

        """;

    [Fact]
    public void Parses_modified_file_with_two_hunks()
    {
        var f = Assert.Single(DiffParser.Parse(Modified));
        Assert.Equal(("src/a.txt", null, 'M', false), (f.Path, f.OldPath, f.Status, f.IsBinary));
        Assert.Equal(2, f.Hunks.Count);
        Assert.StartsWith("diff --git a/src/a.txt", f.HeaderText);
        Assert.EndsWith("+++ b/src/a.txt\n", f.HeaderText);
        var h = f.Hunks[0];
        Assert.Equal((1, 4, 1, 4), (h.OldStart, h.OldCount, h.NewStart, h.NewCount));
        Assert.Equal("@@ -1,4 +1,4 @@ intro", h.Header);
        Assert.Equal(new DiffLine(DiffLineKind.Remove, "two", 2, null), h.Lines[1]);
        Assert.Equal(new DiffLine(DiffLineKind.Add, "TWO", null, 2), h.Lines[2]);
        Assert.Equal(new DiffLine(DiffLineKind.Context, "three", 3, 3), h.Lines[3]);
        var h2 = f.Hunks[1];
        Assert.Equal(DiffLineKind.NoNewline, h2.Lines[^1].Kind);
        Assert.Equal(new DiffLine(DiffLineKind.Add, "z", null, 22), h2.Lines[2]);
    }

    [Fact]
    public void Parses_add_delete_rename_binary()
    {
        const string text = """
            diff --git a/new.txt b/new.txt
            new file mode 100644
            index 0000000..e69de29
            --- /dev/null
            +++ b/new.txt
            @@ -0,0 +1 @@
            +hello
            diff --git a/gone.txt b/gone.txt
            deleted file mode 100644
            index e69de29..0000000
            --- a/gone.txt
            +++ /dev/null
            @@ -1 +0,0 @@
            -bye
            diff --git a/old name.txt b/new name.txt
            similarity index 90%
            rename from old name.txt
            rename to new name.txt
            index 111..222 100644
            --- a/old name.txt
            +++ b/new name.txt
            @@ -1 +1 @@
            -a
            +b
            diff --git a/img.png b/img.png
            index 111..222 100644
            Binary files a/img.png and b/img.png differ
            diff --git a/pure.txt b/moved.txt
            similarity index 100%
            rename from pure.txt
            rename to moved.txt

            """;
        var f = DiffParser.Parse(text);
        Assert.Equal(5, f.Count);
        Assert.Equal(('A', "new.txt"), (f[0].Status, f[0].Path));
        Assert.Equal((0, 1), (f[0].Hunks[0].OldCount, f[0].Hunks[0].NewCount));
        Assert.Equal(('D', "gone.txt"), (f[1].Status, f[1].Path));
        Assert.Equal(('R', "new name.txt", "old name.txt"), (f[2].Status, f[2].Path, f[2].OldPath));
        Assert.True(f[3].IsBinary);
        Assert.Equal("img.png", f[3].Path);
        Assert.Empty(f[3].Hunks);
        Assert.Equal(('R', "moved.txt", "pure.txt"), (f[4].Status, f[4].Path, f[4].OldPath));
        Assert.Empty(f[4].Hunks);
    }

    [Fact]
    public void Empty_input_gives_no_files() => Assert.Empty(DiffParser.Parse(""));

    [Fact]
    public void Patch_for_hunk_contains_only_that_hunk()
    {
        var f = DiffParser.Parse(Modified)[0];
        var patch = PatchBuilder.ForHunk(f, f.Hunks[1]);
        Assert.StartsWith("diff --git a/src/a.txt b/src/a.txt\nindex 111..222 100644\n--- a/src/a.txt\n+++ b/src/a.txt\n@@ -20,3 +20,4 @@\n x\n y\n+z\n w\n\\ No newline at end of file\n", patch);
        Assert.DoesNotContain("TWO", patch);
        // Round trip: parsing the patch gives the same hunk.
        var again = Assert.Single(DiffParser.Parse(patch));
        var h = Assert.Single(again.Hunks);
        Assert.Equal(f.Hunks[1].Header, h.Header);
        Assert.Equal(f.Hunks[1].Lines, h.Lines);
    }
}
