using MainframeHarness.Core.Settings;

namespace MainframeHarness.Core.Tests.Settings;

public class ThemeTests
{
    /// <summary>The sheet the app substitutes into, so a renamed or dropped colour is caught here, not by eye.</summary>
    private static string BaseCss() => File.ReadAllText(Path.Combine(RepoRoot(), "Src", "MainframeHarness", "Assets", "Harness", "harness.rcss"));

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Path.Exists(Path.Combine(dir, ".git"))) // a file in a worktree
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("no repository above the test binary");
    }

    [Fact]
    public void TheStylesheetIsWrittenInGeistAndLatoSwapsOnlyTheTextFont()
    {
        var css = BaseCss();
        Assert.Contains("font-family: Geist;", css, StringComparison.Ordinal);
        Assert.DoesNotContain("LatoLatin", css, StringComparison.Ordinal);

        Assert.DoesNotContain("font-family", ThemeCss.Generate(css, Themes.Mainframe, UiFonts.Geist), StringComparison.Ordinal);
        var lato = ThemeCss.Generate(css, Themes.Mainframe, UiFonts.Lato);
        Assert.StartsWith("body", lato.Split('\n')[1], StringComparison.Ordinal);
        Assert.Equal(css.Split("font-family: Geist;").Length, lato.Split("font-family: LatoLatin;").Length);
        Assert.DoesNotContain("font-family: Geist;", lato, StringComparison.Ordinal);
        Assert.DoesNotContain("JetBrains Mono", lato, StringComparison.Ordinal); // code font rules are left alone

        var both = ThemeCss.Generate(css, Themes.All.First(t => t.Id != Themes.Mainframe.Id), UiFonts.Lato);
        Assert.Contains("font-family: LatoLatin;", both, StringComparison.Ordinal);
        Assert.Equal(UiFonts.Geist, UiFonts.ById("no-such-font"));
    }

    [Fact]
    public void EveryThemeReplacesTheSameColours()
    {
        foreach (var theme in Themes.All.Where(t => t.Id != Themes.Mainframe.Id))
            Assert.Equal(Themes.ThemedColors.Order(), theme.Colors.Keys.Order());
    }

    [Fact]
    public void EveryThemedColourIsStillInTheStylesheet()
    {
        var css = BaseCss();
        foreach (var colour in Themes.ThemedColors)
            Assert.Contains(colour, css, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NoThemeUsesAStatusHueAsItsAccent()
    {
        // Amber means needs you, green ok, red error: a theme that reused one would make status unreadable.
        string[] status = ["#f59e0b", "#22c55e", "#4ade80", "#f87171", "#ef4444"];
        foreach (var theme in Themes.All)
            foreach (var to in theme.Colors.Values)
                Assert.DoesNotContain(to, status);
    }

    [Fact]
    public void TheDefaultThemeChangesNothingButStillHasARule()
    {
        // RmlUi fails to load a style sheet with no rules, so the generated sheet is never only a comment.
        var css = ThemeCss.Generate(BaseCss(), Themes.Mainframe);
        Assert.Contains("theme-none {", css, StringComparison.Ordinal);
        Assert.DoesNotContain("body", css, StringComparison.Ordinal);
    }

    [Fact]
    public void AThemeThatMatchesNoRuleStillHasARule()
    {
        var theme = new Theme("t", "T", "", new Dictionary<string, string>(StringComparer.Ordinal) { ["#abcdef"] = "#ff0000" });
        var css = ThemeCss.Generate(".a { color: #2c3039; }", theme);
        Assert.Contains("theme-none {", css, StringComparison.Ordinal);
        Assert.DoesNotContain(".a", css, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyRulesWithAThemedColourAreKept()
    {
        var theme = new Theme("t", "T", "", new Dictionary<string, string>(StringComparer.Ordinal) { ["#2c3039"] = "#ff0000" });
        var css = ThemeCss.Generate(".a { color: #2c3039; } .b { color: #9aa1b0; }", theme);
        Assert.Contains(".a { color: #ff0000; }", css, StringComparison.Ordinal);
        Assert.DoesNotContain(".b", css, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAlphaSuffixSurvivesAndUppercaseIsMatched()
    {
        var theme = new Theme("t", "T", "", new Dictionary<string, string>(StringComparer.Ordinal) { ["#2563eb"] = "#112233" });
        var css = ThemeCss.Generate(".s:hover { background-color: #2563EB66; }", theme);
        Assert.Contains("#11223366", css, StringComparison.Ordinal);
    }

    [Fact]
    public void ACommentHoldingABraceDoesNotSplitTheNextRule()
    {
        var theme = new Theme("t", "T", "", new Dictionary<string, string>(StringComparer.Ordinal) { ["#2c3039"] = "#ff0000" });
        var css = ThemeCss.Generate("/* a { brace */ .a { color: #2c3039; }", theme);
        Assert.Contains(".a { color: #ff0000; }", css, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnclosedRuleIsDroppedRatherThanThrowing()
    {
        var theme = new Theme("t", "T", "", new Dictionary<string, string>(StringComparer.Ordinal) { ["#2c3039"] = "#ff0000" });
        var css = ThemeCss.Generate(".a { color: #2c3039; } .b { color: #2c3039;", theme);
        Assert.Contains(".a", css, StringComparison.Ordinal);
        Assert.DoesNotContain(".b", css, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryThemeSubstitutesIntoTheRealStylesheet()
    {
        var baseCss = BaseCss();
        foreach (var theme in Themes.All.Where(t => t.Id != Themes.Mainframe.Id))
        {
            var css = ThemeCss.Generate(baseCss, theme);
            Assert.Contains("#1d4ed8", baseCss, StringComparison.Ordinal);
            Assert.DoesNotContain("#1d4ed8", css, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(theme.Colors["#1d4ed8"], css, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AnUnknownThemeIdFallsBackToTheDefault()
    {
        Assert.Equal(Themes.Mainframe, Themes.ById("no-such-theme"));
        Assert.Equal(Themes.Mainframe, Themes.ById(null));
        Assert.Equal(Themes.Orchid, Themes.ById("ORCHID"));
    }

    [Fact]
    public void TheChosenThemeSurvivesASaveAndLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), $"harness-theme-{Guid.NewGuid():N}.json");
        try
        {
            new HarnessSettings { Theme = Themes.Lagoon.Id }.Save(path);
            Assert.Equal(Themes.Lagoon.Id, HarnessSettings.Load(path).Theme);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
