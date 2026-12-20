using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class GamingIdeasTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    private static GameRecord Game(string platform, string title, string? genre, int? year = null, string? series = null) => new()
    {
        PlatformId = platform,
        Title = title,
        SortTitle = title.ToLowerInvariant(),
        Genre = genre,
        Year = year,
        Series = series,
    };

    private static (LibraryDatabase Db, Dictionary<string, GameRecord> Games) Library(TempDir tmp, params GameRecord[] games)
    {
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "games", "Z:\\", false);
        db.AddGames(games.Select((g, i) => (g, (IReadOnlyList<GameFileRecord>)[new GameFileRecord { RootId = root.Id, RelativePath = $"{i}.rom", Size = 10 }])).ToList());
        foreach (var g in games.Where(g => g.Series is not null))
            db.SaveMetadata(g, []);
        return (db, games.ToDictionary(g => $"{g.PlatformId}/{g.Title}"));
    }

    [Fact]
    public void Suggests_unplayed_games_like_the_ones_played_most()
    {
        using var tmp = new TempDir();
        var (db, games) = Library(tmp,
            Game("megadrive", "Run Hero", "Platform", 1992, "Run Hero"),
            Game("gb", "Run Hero", "Platform", 1992, "Run Hero"),
            Game("megadrive", "Run Hero 2", "Platform", 1993, "Run Hero"),
            Game("megadrive", "Jump Kid", "Platform", 1992),
            Game("snes", "Hop Frog", "Platform", 1994),
            Game("snes", "Tank Battle", "Strategy", 1994),
            Game("megadrive", "Quiz Night", "Quiz", 1992),
            Game("snes", "Chess Master", "Board game", 1991),
            Game("magazines", "Platform Monthly", "Platform", 1992));
        db.RecordPlay(games["megadrive/Jump Kid"].Id, Now.AddDays(-3), 7200, "RetroArch");
        db.RecordPlay(games["megadrive/Jump Kid"].Id, Now.AddDays(-2), 3600, "RetroArch");
        db.RecordPlay(games["snes/Tank Battle"].Id, Now.AddDays(-400), 300, "RetroArch");

        var (ideas, basis) = db.GetGamingIdeas(4, nowUtc: Now);
        // Platform games first, the Mega Drive ones ahead of the SNES one; then the strategy machine's other game.
        // The game played, the magazine and the second copy of Run Hero are never offered.
        Assert.Equal(["Run Hero", "Run Hero 2", "Hop Frog", "Quiz Night"], ideas.Select(g => g.Title));
        Assert.Equal("Games you haven't played yet, picked from the 2 games you have played. You play mostly Platform and Strategy games, on Mega Drive and SNES.",
            basis.Replace("Sega Mega Drive", "Mega Drive").Replace("Super Nintendo", "SNES").Replace("Mega Drive / Genesis", "Mega Drive"));

        Assert.Equal(2, db.GetGamingIdeas(2, nowUtc: Now).Games.Count);
        // Only games the filter finds may be offered.
        var strategy = db.GetGamingIdeas(5, new GameQuery(PlatformId: "snes"), Now).Games;
        Assert.Equal(["Hop Frog", "Chess Master"], strategy.Select(g => g.Title));
    }

    [Fact]
    public void With_nothing_played_the_best_rated_games_are_offered_and_a_series_gives_two_at_most()
    {
        var library = new[]
        {
            new IdeaCandidate { Id = 1, PlatformId = "nes", SortTitle = "a", Rating = 60 },
            new IdeaCandidate { Id = 2, PlatformId = "nes", SortTitle = "b", Rating = 90 },
            new IdeaCandidate { Id = 3, PlatformId = "nes", SortTitle = "c", Rating = 75, HasBox = true },
        };
        var none = GamingIdeas.Pick(library, 2, Now);
        Assert.Equal([3L, 2L], none.Ids);
        Assert.StartsWith("Nothing has been played yet", none.Basis);

        var saga = Enumerable.Range(1, 6).Select(i => new IdeaCandidate
        {
            Id = i,
            PlatformId = "nes",
            SortTitle = $"saga {i}",
            Genre = "RPG",
            Series = "Saga",
            PlayCount = i == 1 ? 1 : 0,
            PlaySeconds = i == 1 ? 3600 : 0,
        }).Append(new IdeaCandidate { Id = 9, PlatformId = "nes", SortTitle = "other quest", Genre = "RPG" });
        Assert.Equal([2L, 3L, 9L], GamingIdeas.Pick(saga, 5, Now).Ids);
    }
}
