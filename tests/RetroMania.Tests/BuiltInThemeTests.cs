using RetroMania.Core.Themes;

namespace RetroMania.Tests;

public class BuiltInThemeTests
{
    [Fact]
    public void TenThemesComeWithTheApp_EachWithItsOwnIdAndName()
    {
        Assert.Equal(10, BuiltInThemes.All.Count);
        Assert.Equal(10, BuiltInThemes.All.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(10, BuiltInThemes.All.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(BuiltInThemes.All, t => Assert.True(t.BuiltIn));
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
