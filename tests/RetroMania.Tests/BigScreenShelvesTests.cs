using RetroMania.Core.Data;
using RetroMania.Core.Library;
using RetroMania.Core.Lists;
using RetroMania.Core.Stores;

namespace RetroMania.Tests;

public class BigScreenShelvesTests
{
    private static LibraryDatabase Library(TempDir tmp)
    {
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "Games", "Q:\\", false);
        var n = 0;
        void Add(string platform, string title, string genre, string? tags = null, bool favourite = false) =>
            db.AddGames([(new GameRecord
            {
                PlatformId = platform,
                Title = title,
                SortTitle = title.ToLowerInvariant(),
                Genre = genre,
                Tags = tags,
                IsFavourite = favourite,
            }, [new GameFileRecord { RootId = root.Id, RelativePath = $"g{n++}.rom", Size = 1 }])]);
        Add("amiga", "Turrican", "Platform", favourite: true);
        Add("c64", "Turrican", "Platform");
        Add("amiga", "Lotus Turbo Challenge", "Racing");
        Add("snes", "Super Mario World", "Platform");
        Add(SteamStore.StoreId, "Half-Life", "Shooter");
        Add(SteamStore.StoreId, "Portal", "Puzzle", StoreLibrary.NotInstalled);
        Add("gog", "Dungeon Keeper", "Strategy", StoreLibrary.NotInstalled);
        return db;
    }

    private static IEnumerable<string> Titles(BigShelf shelf) => shelf.Games.Select(g => g[0].Title);

    [Fact]
    public void Tabs_are_home_favourites_game_lists_then_each_machine_and_store_with_a_game_on_this_pc()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);

        var tabs = BigScreenShelves.Tabs(db);

        Assert.Equal([null, BigScreenShelves.Favourites, BigScreenShelves.Lists], tabs.Take(3).Select(t => t.Id));
        // No journeys yet, so no Journeys tab; GOG has only a game that isn't installed, so no GOG tab.
        Assert.DoesNotContain(tabs, t => t.Id == BigScreenShelves.Journeys);
        Assert.DoesNotContain(tabs, t => t.Id == "gog");
        Assert.Contains(tabs, t => t.Id == SteamStore.StoreId);
        Assert.Contains(tabs, t => t.Id == "amiga");
    }

    [Fact]
    public void A_store_game_that_is_not_on_this_pc_is_on_no_shelf()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);

        var home = BigScreenShelves.Build(db, null);
        var steam = BigScreenShelves.Build(db, SteamStore.StoreId);

        Assert.DoesNotContain(home.SelectMany(s => s.Games).SelectMany(g => g), g => g.Title is "Portal" or "Dungeon Keeper");
        Assert.All(steam, s => Assert.Equal(["Half-Life"], Titles(s)));
        Assert.DoesNotContain(home, s => s.Title == "GOG");
    }

    [Fact]
    public void A_game_on_two_machines_is_one_tile_with_both_versions()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);

        var best = BigScreenShelves.Build(db, null).First(s => s.Title == "Best rated");

        var turrican = Assert.Single(best.Games, g => g[0].Title == "Turrican");
        Assert.Equal(["amiga", "c64"], turrican.Select(v => v.PlatformId).Order());
        // On the Amiga's own tab it is the Amiga version alone.
        var amiga = BigScreenShelves.Build(db, "amiga").First(s => s.Title == "All games A to Z");
        Assert.Equal("amiga", Assert.Single(Assert.Single(amiga.Games, g => g[0].Title == "Turrican")).PlatformId);
    }

    [Fact]
    public void Game_lists_and_journeys_have_a_shelf_each()
    {
        using var tmp = new TempDir();
        var db = Library(tmp);
        var rules = new GameListRules { Groups = [new RuleGroup(RuleField.Genre, ["platform"])] };
        db.AddGameList("Platformers", "platform games", rules.ToJson());
        var games = db.QueryGames(new GameQuery()).ToDictionary(g => (g.PlatformId, g.Title));
        db.AddJourney(new JourneyDraft("Run and jump", "A short tour.",
        [
            new JourneyStop(games[("snes", "Super Mario World")], "Start here."),
            new JourneyStop(games[("amiga", "Turrican")], "Then this."),
        ]), "the story of platform games");

        var lists = BigScreenShelves.Build(db, BigScreenShelves.Lists);
        var journeys = BigScreenShelves.Build(db, BigScreenShelves.Journeys);

        var platformers = Assert.Single(lists, s => s.Title == "Platformers");
        Assert.Equal(["Super Mario World", "Turrican"], Titles(platformers).Order());
        var journey = Assert.Single(journeys);
        // A journey keeps its order and its stops are not joined with other versions.
        Assert.Equal(("Run and jump", "0 of 2 stops visited"), (journey.Title, journey.Note));
        Assert.Equal(["Super Mario World", "Turrican"], Titles(journey));
        Assert.All(journey.Games, g => Assert.Single(g));
        Assert.Contains(BigScreenShelves.Tabs(db), t => t.Id == BigScreenShelves.Journeys);
    }
}
