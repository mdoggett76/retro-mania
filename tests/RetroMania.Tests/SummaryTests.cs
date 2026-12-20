using System.Globalization;
using System.Text.Json;
using RetroMania.Core.Achievements;
using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class SummaryTests
{
    private static PlayedSession Played(long game, string title, string platform, string? genre, int? year, DateTime local, int seconds) => new()
    {
        GameId = game,
        Title = title,
        PlatformId = platform,
        Genre = genre,
        Year = year,
        StartedAt = DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
        Seconds = seconds,
    };

    private static readonly PlayedSession[] Sessions =
    [
        Played(1, "Road Rash", "megadrive", "Racing, Action", 1991, new DateTime(2025, 3, 1, 20, 0, 0), 3600),
        Played(1, "Road Rash", "megadrive", "Racing, Action", 1991, new DateTime(2025, 3, 2, 21, 0, 0), 1800),
        Played(2, "Zelda", "snes", "Adventure", 1992, new DateTime(2025, 3, 2, 9, 0, 0), 600),
        Played(2, "Zelda", "snes", "Adventure", 1992, new DateTime(2025, 7, 10, 9, 30, 0), 7200),
        Played(3, "A Magazine", "magazines", null, null, new DateTime(2026, 1, 5, 12, 0, 0), 0),
        Played(1, "Road Rash", "megadrive", "Racing, Action", 1991, new DateTime(2026, 1, 6, 12, 0, 0), 300),
    ];

    [Fact]
    public void All_time_adds_up_every_session_and_ranks_games_genres_and_machines()
    {
        var stats = PlayStats.Build(Sessions, new StatsPeriod(), p => p.ToUpperInvariant());
        Assert.Equal((13500L, 6, 5, 3), (stats.TotalSeconds, stats.Sessions, stats.DaysPlayed, stats.Games.Count));
        Assert.Equal([("Zelda", 7800L, 2), ("Road Rash", 5700L, 3), ("A Magazine", 0L, 1)], stats.Games.Select(g => (g.Title, g.Seconds, g.Sessions)));
        Assert.Equal([("Adventure", 7800L), ("Racing", 5700L)], stats.Genres.Select(g => (g.Name, g.Seconds)));
        Assert.Equal(["SNES", "MEGADRIVE", "MAGAZINES"], stats.Machines.Select(m => m.Name));
        Assert.Equal([("1990s", 13500L)], stats.Decades.Select(d => (d.Name, d.Seconds)));
        Assert.Equal(("Zelda", 7200), stats.LongestSession);
        Assert.Equal((new DateTime(2025, 7, 10), 7200L), stats.BusiestDay);
        Assert.Equal(2, stats.LongestStreak);
        Assert.Equal(2250, stats.AverageSession);
        // March 2025 to January 2026, month by month.
        Assert.Equal(("month", 11), (stats.TimelineUnit, stats.Timeline.Count));
        Assert.Equal(6000, stats.Timeline[0].Seconds);
        Assert.Equal(7, stats.Weekdays.Count);
        Assert.Equal(7800, stats.Hours[9].Seconds);
        Assert.Equal([2026, 2025], PlayStats.Years(Sessions));
        Assert.Equal([3, 7], PlayStats.Months(Sessions, 2025));
    }

    [Fact]
    public void A_year_or_a_month_counts_only_its_own_sessions()
    {
        var year = PlayStats.Build(Sessions, new StatsPeriod(2026), p => p);
        Assert.Equal((300L, 2, 2), (year.TotalSeconds, year.Sessions, year.Games.Count));
        // Road Rash was first played in 2025, so only the magazine is new in 2026.
        Assert.Equal(1, year.NewGames);
        Assert.Equal(("month", 12, 300L), (year.TimelineUnit, year.Timeline.Count, year.Timeline[0].Seconds));

        var month = PlayStats.Build(Sessions, new StatsPeriod(2025, 3), p => p);
        Assert.Equal((6000L, 3, 2, 2), (month.TotalSeconds, month.Sessions, month.DaysPlayed, month.NewGames));
        Assert.Equal(("day", 31), (month.TimelineUnit, month.Timeline.Count));
        Assert.Equal([3600L, 2400L], month.Timeline.Take(2).Select(d => d.Seconds));

        var empty = PlayStats.Build(Sessions, new StatsPeriod(2024), p => p);
        Assert.Equal((0L, 0, 0), (empty.TotalSeconds, empty.Sessions, empty.Games.Count));
        Assert.Null(empty.LongestSession);
        Assert.Equal(new DateTime(2025, 4, 1), new StatsPeriod(2025, 3).End);
        Assert.Null(new StatsPeriod().Start);
    }

    [Fact]
    public void Play_sessions_are_read_back_with_their_games()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var game = new GameRecord { PlatformId = "snes", Title = "Zelda", SortTitle = "zelda", Genre = "Adventure", Year = 1992 };
        db.AddGames([(game, [])]);
        db.RecordPlay(game.Id, new DateTime(2025, 3, 1, 12, 0, 0, DateTimeKind.Utc), 90, "RetroArch");
        var session = Assert.Single(db.GetPlayedSessions());
        Assert.Equal(("Zelda", "snes", "Adventure", 1992, 90), (session.Title, session.PlatformId, session.Genre, session.Year, session.Seconds));
        Assert.Equal(new DateTime(2025, 3, 1, 12, 0, 0, DateTimeKind.Utc), session.Started.ToUniversalTime());
    }

    [Fact]
    public void Earned_achievements_are_read_and_one_earned_in_both_modes_counts_once()
    {
        using var doc = JsonDocument.Parse("""
            [
              {"Date":"2022-01-02 10:00:00","HardcoreMode":0,"AchievementID":5,"Title":"Second","Points":"5","GameTitle":"Zelda","GameID":355,"ConsoleName":"SNES"},
              {"Date":"2022-01-01 22:41:48","HardcoreMode":1,"AchievementID":175333,"Title":"First","Description":"Do it","BadgeName":"228985","Points":10,"GameTitle":"Persona","GameID":3164,"ConsoleName":"PSP"},
              {"Date":"2022-01-01 22:41:48","HardcoreMode":0,"AchievementID":175333,"Title":"First","Points":10,"GameTitle":"Persona","GameID":3164},
              {"Title":"No date"}
            ]
            """);
        var unlocks = RaClient.ParseUnlocks(doc.RootElement);
        Assert.Equal([("First", true, 10, "Persona"), ("Second", false, 5, "Zelda")], unlocks.Select(u => (u.Title, u.Hardcore, u.Points, u.GameTitle)));
        Assert.Equal(new DateTime(2022, 1, 1, 22, 41, 48, DateTimeKind.Utc), unlocks[0].Earned);
        using var none = JsonDocument.Parse("{}");
        Assert.Empty(RaClient.ParseUnlocks(none.RootElement));
    }
}
