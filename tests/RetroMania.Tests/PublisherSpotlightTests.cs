using RetroMania.Core.Data;
using RetroMania.Core.Publishers;

namespace RetroMania.Tests;

public class PublisherSpotlightTests
{
    private static GameRecord Game(long id, string platform, string title, string? publisher = null, string? developer = null, int? rating = null) =>
        new() { Id = id, PlatformId = platform, Title = title, SortTitle = title.ToLowerInvariant(), Publisher = publisher, Developer = developer, Rating = rating };

    private static Spotlight Spot(string id, params GameRecord[] games) =>
        PublisherLibrary.For(PublisherCatalog.Find(id)!, PublisherLibrary.ByTitle(games), games);

    [Fact]
    public void The_list_ships_with_the_app_and_every_publisher_is_complete()
    {
        var all = PublisherCatalog.All;
        Assert.True(all.Count >= 40);
        Assert.Equal(all.Count, all.Select(p => p.Id).Distinct().Count());
        foreach (var name in new[] { "The Bitmap Brothers", "Codemasters", "Sensible Software" })
            Assert.Contains(all, p => p.Name == name);
        foreach (var p in all)
        {
            Assert.True(p.Bio.Length > 120, p.Name);
            Assert.InRange(p.Founded, 1880, 2000);
            Assert.True(p.Games.Count >= 6, p.Name);
            Assert.True(p.Logo is null || p.LogoSite is "commons" or "en", p.Name);
            Assert.All(p.Games, g => Assert.All(g.Reviews, r => Assert.True(r.By.Length > 0 && r.Score.Length > 0)));
        }
        // Most of the games carry the scores they were given at the time.
        var games = all.SelectMany(p => p.Games).ToList();
        Assert.True(games.Count(g => g.Reviews.Count > 0) * 10 >= games.Count * 6);
    }

    [Fact]
    public void A_game_can_be_played_only_when_it_is_in_the_library()
    {
        var spot = Spot("bitmap-brothers", Game(1, "amiga", "Gods"), Game(2, "megadrive", "Gods"), Game(3, "amiga", "Speedball 2 - Brutal Deluxe"),
            Game(4, "amiga", "Xenon 2"), Game(5, "amiga", "Lemmings"));
        var gods = spot.Games.Single(g => g.Game.Title == "Gods");
        Assert.Equal([1L, 2L], gods.Copies.Select(c => c.Id).Order());
        Assert.True(spot.Games.Single(g => g.Game.Title.StartsWith("Speedball 2", StringComparison.Ordinal)).InLibrary);
        // A library that names the game without its subtitle still has it.
        Assert.True(spot.Games.Single(g => g.Game.Title.StartsWith("Xenon 2", StringComparison.Ordinal)).InLibrary);
        Assert.False(spot.Games.Single(g => g.Game.Title == "The Chaos Engine").InLibrary);
        // The first Xenon and the first Speedball are different games from their sequels.
        Assert.False(spot.Games.Single(g => g.Game.Title == "Xenon").InLibrary);
        Assert.False(spot.Games.Single(g => g.Game.Title == "Speedball").InLibrary);
        Assert.Equal(3, spot.Owned);
    }

    [Fact]
    public void Other_games_crediting_the_publisher_are_listed_once_each()
    {
        var spot = Spot("ocean", Game(1, "c64", "Wizball", "Ocean Software Ltd."), Game(2, "amiga", "Pang", "Ocean", rating: 80),
            Game(3, "atarist", "Pang", "Ocean"), Game(4, "zxspectrum", "Cabal", "Ocean Software / Taito"), Game(5, "amiga", "Oceanic", "Oceania Games"),
            Game(6, "nes", "Zelda", "Nintendo"));
        Assert.True(spot.Games.Single(g => g.Game.Title == "Wizball").InLibrary);
        Assert.Equal(["Pang", "Cabal"], spot.More.Select(g => g.Title));
    }

    [Fact]
    public void Big_screen_has_a_shelf_for_each_publisher_with_a_game_to_play()
    {
        using var tmp = new TempDir();
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        foreach (var (platform, title) in new[] { ("amiga", "Cannon Fodder"), ("megadrive", "Cannon Fodder"), ("amiga", "Mega lo Mania"), ("amiga", "Some Other Game") })
            db.AddGames([(new GameRecord { PlatformId = platform, Title = title, SortTitle = title.ToLowerInvariant() },
                [new GameFileRecord { RootId = root.Id, RelativePath = $"{platform}-{Guid.NewGuid():N}.bin", Size = 1 }])]);

        Assert.Contains(RetroMania.Core.Library.BigScreenShelves.Tabs(db), t => t.Id == RetroMania.Core.Library.BigScreenShelves.Publishers);
        var shelf = Assert.Single(RetroMania.Core.Library.BigScreenShelves.Build(db, RetroMania.Core.Library.BigScreenShelves.Publishers));
        Assert.Equal("Sensible Software", shelf.Title);
        // The list's own order, and both copies of Cannon Fodder in one tile.
        Assert.Equal(["Mega lo Mania", "Cannon Fodder"], shelf.Games.Select(g => g[0].Title));
        Assert.Equal(2, shelf.Games[1].Count);
        Assert.Contains("2 of 10", shelf.Note);
    }

    [Theory]
    [InlineData("Ocean Software Ltd.", "ocean")]
    [InlineData("The Bitmap Brothers", "bitmapbrothers")]
    [InlineData("U.S. Gold Ltd", "usgold")]
    [InlineData("Electronic Arts, Inc.", "electronicarts")]
    public void Company_names_match_with_or_without_their_endings(string name, string key) =>
        Assert.Equal(key, PublisherLibrary.Company(name));
}
