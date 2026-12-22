using RetroMania.Core.Library;
using SkiaSharp;

namespace RetroMania.Tests;

public class YearInReviewTests
{
    private static PlayedSession Session(long id, string title, string platform, string genre, string started, int seconds) =>
        new() { GameId = id, Title = title, PlatformId = platform, Genre = genre, StartedAt = started, Seconds = seconds };

    [Fact]
    public void The_picture_is_a_png_of_the_right_size_with_or_without_covers()
    {
        var sessions = new[]
        {
            Session(1, "Turrican II", "amiga", "Shooter", "2026-03-01T20:00:00Z", 7200),
            Session(1, "Turrican II", "amiga", "Shooter", "2026-03-02T20:00:00Z", 3600),
            Session(2, "A game with a very long name that would never fit across the picture in one line", "snes", "Platform", "2026-05-01T20:00:00Z", 900),
        };
        var stats = PlayStats.Build(sessions, new StatsPeriod(2026), id => id.ToUpperInvariant());

        var png = YearInReview.Render(stats, stats.Games.Select(g => new ReviewGame(g.Title, g.PlatformId, g.Seconds, @"Z:\nowhere\cover.png")).ToList());

        using var bitmap = SKBitmap.Decode(png);
        Assert.Equal((YearInReview.Width, YearInReview.Height), (bitmap.Width, bitmap.Height));
        // Not a blank sheet: the heading's ink is on it.
        Assert.Contains(Enumerable.Range(64, 600).Select(x => bitmap.GetPixel(x, 150)), p => p.Red > 200 && p.Green > 200);
    }

    [Fact]
    public void An_empty_period_still_draws_and_the_words_read_well()
    {
        var stats = PlayStats.Build([], new StatsPeriod(2026, 12), id => id);

        Assert.NotEmpty(YearInReview.Render(stats, []));
        Assert.Equal("My gaming so far", YearInReview.Heading(new StatsPeriod()));
        Assert.Equal("My 2026 in games", YearInReview.Heading(new StatsPeriod(2026)));
        Assert.Equal("1 hour", YearInReview.Hours(3700));
        Assert.Equal("35 minutes", YearInReview.Hours(35 * 60));
        Assert.Equal("42 hours", YearInReview.Hours(42 * 3600 + 100));
    }
}
