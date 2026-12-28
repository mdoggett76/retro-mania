using RetroMania.Core.Data;
using RetroMania.Core.Library;

namespace RetroMania.Tests;

public class SimilarGamesTests
{
    private static GameRecord Game(string platform, string title, string? genre, int? year = null, string? series = null, string? developer = null) => new()
    {
        PlatformId = platform,
        Title = title,
        SortTitle = title.ToLowerInvariant(),
        Genre = genre,
        Year = year,
        Series = series,
        Developer = developer,
    };

    private static (LibraryDatabase Db, Dictionary<string, GameRecord> Games) Library(TempDir tmp, params GameRecord[] games)
    {
        var db = new LibraryDatabase(Path.Combine(tmp.Path, "library.db"));
        var root = db.GetOrCreateRoot("ABCD1234", "ROMS", "games", "Z:\\", false);
        db.AddGames(games.Select((g, i) => (g, (IReadOnlyList<GameFileRecord>)[new GameFileRecord { RootId = root.Id, RelativePath = $"{i}.rom", Size = 10 }])).ToList());
        // The series comes with the game info looked up after a game is added.
        foreach (var g in games.Where(g => g.Series is not null))
            db.SaveMetadata(g, []);
        return (db, games.ToDictionary(g => $"{g.PlatformId}/{g.Title}"));
    }

    [Fact]
    public void Among_games_alike_in_genre_the_one_whose_description_says_the_same_things_comes_first()
    {
        GameRecord Described(string title, string description)
        {
            var g = Game("amiga", title, "Platform", 1990);
            g.Description = description;
            return g;
        }
        var game = Described("Jet Trooper", "A soldier with a jetpack fights aliens across a hostile planet.");
        game.Id = 1;
        // All three score the same on genre, machine and year; they would otherwise come out A to Z.
        var shortlist = new[] { (Id: 2L, Score: 24.0), (Id: 3L, Score: 24.0), (Id: 4L, Score: 24.0) };
        var words = new Dictionary<long, string?>
        {
            [2] = "A plumber jumps on mushrooms to rescue a princess.",
            [3] = "Guide the hero through levels of the game.",
            [4] = "Strap on your jetpack and blast the alien hordes on a distant planet.",
        };

        Assert.Equal([4L, 2L, 3L], SimilarGames.PickByText(game, shortlist, words, 3));
        // "Aliens" meets "alien"; everyday words such as "game" and "levels" are not counted.
        Assert.Contains("alien", SimilarGames.Words(game.Description));
        Assert.Empty(SimilarGames.Words("The game has levels with players"));
        // Nothing to compare: the order stays.
        game.Description = null;
        Assert.Equal([2L, 3L, 4L], SimilarGames.PickByText(game, shortlist, words, 3));
    }

    [Fact]
    public void A_shared_series_still_beats_a_matching_description()
    {
        var game = Game("amiga", "Jet Trooper", "Platform", 1990);
        game.Description = "A soldier with a jetpack fights aliens.";
        var shortlist = new[] { (Id: 2L, Score: 74.0), (Id: 3L, Score: 24.0) };
        var words = new Dictionary<long, string?> { [2] = "A sequel.", [3] = "A jetpack soldier fights aliens." };
        Assert.Equal([2L, 3L], SimilarGames.PickByText(game, shortlist, words, 2));
    }

    [Fact]
    public void Picks_the_same_series_first_then_shared_genres_and_never_another_copy_of_the_game()
    {
        using var tmp = new TempDir();
        var (db, games) = Library(tmp,
            Game("snes", "Street Brawl II", "Fighter, Action", 1992, "Street Brawl", "Capsule"),
            Game("megadrive", "Street Brawl II", "Fighter, Action", 1993, "Street Brawl", "Capsule"),
            Game("megadrive", "Street Brawl Alpha", "Fighter", 1996, "Street Brawl"),
            Game("snes", "Fatal Fists", "Fighter, Action", 1993),
            Game("megadrive", "Deadly Duel", "Fighter", 1999),
            Game("snes", "Kart Race", "Racing", 1992),
            Game("snes", "Space Blaster", "Action, Shooter", 1992),
            Game("magazines", "Fighter Monthly", "Fighter", 1992));

        var similar = db.GetSimilarGames(games["snes/Street Brawl II"]);
        // The series game, then the one sharing both genres on the same machine, then one sharing a genre.
        // The Mega Drive copy of the same game and the magazine are never offered.
        Assert.Equal(["Street Brawl Alpha", "Fatal Fists", "Space Blaster"], similar.Select(g => g.Title));

        // With one genre shared by all, the same machine and a closer year decide.
        Assert.Equal(["Street Brawl Alpha"], db.GetSimilarGames(games["megadrive/Deadly Duel"], 1).Select(g => g.Title));
        // Nothing shares a genre with the racing game, and extras have no similar games.
        Assert.Empty(db.GetSimilarGames(games["snes/Kart Race"]));
        Assert.Empty(db.GetSimilarGames(games["magazines/Fighter Monthly"]));
    }

    [Fact]
    public void A_game_with_no_genre_or_series_has_no_similar_games_and_copies_are_offered_once()
    {
        using var tmp = new TempDir();
        var (db, games) = Library(tmp,
            Game("nes", "Mystery", null),
            Game("nes", "Puzzle Box", "Puzzle", 1989),
            Game("nes", "Block Drop", "Puzzle", 1989),
            Game("gb", "Block Drop", "Puzzle", 1989),
            Game("gb", "Gem Swap", "Puzzle", 2001));

        Assert.Empty(db.GetSimilarGames(games["nes/Mystery"]));
        // Block Drop is in the library twice; the copy on the same machine is the one offered.
        var similar = db.GetSimilarGames(games["nes/Puzzle Box"]);
        Assert.Equal([("Block Drop", "nes"), ("Gem Swap", "gb")], similar.Select(g => (g.Title, g.PlatformId)));
    }

    [Fact]
    public void Genre_names_with_wildcard_characters_are_matched_as_written()
    {
        using var tmp = new TempDir();
        var (db, games) = Library(tmp,
            Game("nes", "One", "Beat_em up"),
            Game("nes", "Two", "Beat_em up"),
            Game("nes", "Three", "Beatxem up"));

        Assert.Equal(["Two"], db.GetSimilarGames(games["nes/One"]).Select(g => g.Title));
    }
}
