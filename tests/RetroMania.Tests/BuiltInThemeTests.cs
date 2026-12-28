using RetroMania.Core.Themes;

namespace RetroMania.Tests;

public class BuiltInThemeTests
{
    [Fact]
    public void TwentyThemesComeWithTheApp_EachWithItsOwnIdAndName()
    {
        Assert.Equal(20, BuiltInThemes.All.Count);
        Assert.Equal(20, BuiltInThemes.All.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(20, BuiltInThemes.All.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(BuiltInThemes.All, t => Assert.True(t.BuiltIn));
    }

    [Fact]
    public void TenAreOriginalAndTenAreFromThemeMania()
    {
        Assert.Equal(10, BuiltInThemes.Original.Count);
        Assert.All(BuiltInThemes.Original, t => Assert.Equal(ThemeManiaThemes.OriginalGroup, t.Group));
        Assert.Equal(["Reactor", "Aqua", "Aurora", "Flight", "Frontier", "Glacial", "Jungle", "Lava", "Nightmare", "Shipwrecked"],
            ThemeManiaThemes.All.Select(t => t.Name));
        Assert.All(ThemeManiaThemes.All, t => Assert.Equal(ThemeManiaThemes.Group, t.Group));
        Assert.All(ThemeManiaThemes.All, t => Assert.StartsWith("tm-", t.Id));
        // The group survives a copy of the theme, and a user's copy of one is their own.
        Assert.Equal(ThemeManiaThemes.Group, ThemeManiaThemes.All[0].Clone().Group);
        Assert.Equal(10, ThemeManiaThemes.All.Select(t => string.Join('|', t.Placed!.Select(r => $"{r.Pane}{r.X},{r.Y},{r.W},{r.H}"))).Distinct().Count());
    }

    [Fact]
    public void AThemeManiaAccentThatIsTooDeepToReadIsLifted()
    {
        Assert.Equal("#E8AC28", ThemeManiaThemes.Readable("#E8AC28", "#060D15"));
        var lifted = ThemeManiaThemes.Readable("#0A8074", "#050B0C");
        Assert.NotEqual("#0A8074", lifted);
        Assert.True(ThemePalette.Contrast(lifted, "#050B0C") >= 4.5);
    }

    [Fact]
    public void EveryLayoutShowsTheMainDisplaysFourPanesWithoutOverlapAndFillsIt()
    {
        foreach (var theme in BuiltInThemes.All)
        {
            Assert.Empty(theme.Problems());
            var placed = theme.AsPlaced();
            Assert.Equal(4, placed.Count(r => r.Visible));
            Assert.DoesNotContain(placed, r => r.Pane == PaneId.Navigation);
            Assert.Equal(PaneRect.Columns * PaneRect.Rows, placed.Sum(r => r.W * r.H), 1);
        }
    }

    [Fact]
    public void TheLayoutsDiffer_WithPanesBothUprightAndLyingFlat()
    {
        var placed = BuiltInThemes.All.Where(t => t.Placed is not null).ToList();
        Assert.True(placed.Count >= 7);
        foreach (var pane in new[] { PaneId.Featured, PaneId.Info })
        {
            Assert.Contains(placed, t => t.Placed!.First(r => r.Pane == pane).IsHorizontal);
            Assert.Contains(placed, t => !t.Placed!.First(r => r.Pane == pane).IsHorizontal);
        }
    }
}
